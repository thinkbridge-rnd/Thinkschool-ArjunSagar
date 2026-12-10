# Configuration done right (Day 4 Task 7)

The JWT settings were already strongly typed, bound through DI, validated at startup and injected through `IOptions<JwtOptions>`.
Nothing in the production code changed for this task: no keys, defaults, registration or injection. This task adds the explanation, a
precedence test and a "no secrets in Git" test.

## The code (unchanged)

**`Services/JwtOptions.cs`**
```csharp
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required] public string Issuer { get; init; } = null!;
    [Required] public string Audience { get; init; } = null!;
    /// <summary>Base64-encoded HS256 key of at least 256 bits. Supplied via user secrets / environment.</summary>
    [Required] public string SigningKey { get; init; } = null!;
    [Range(1, 1440)] public int AccessTokenMinutes { get; init; } = 15;
    [Range(1, 90)]   public int RefreshTokenDays { get; init; } = 7;

    public byte[] GetSigningKeyBytes() { /* base64, at least 32 bytes; the error never echoes the key */ }
}
```
The assignment's example uses `TimeSpan AccessTokenLifetime`; this project keeps `AccessTokenMinutes` and `RefreshTokenDays` so existing
configuration, tokens and tests stay valid.

**`appsettings.json`** (no signing key; it is a secret)
```json
"Jwt": { "Issuer": "QuotesApi", "Audience": "QuotesApi.Clients", "AccessTokenMinutes": 15, "RefreshTokenDays": 7 }
```

**DI registration (`Extensions/AuthExtensions.cs`)**: the same as `services.Configure<JwtOptions>(config.GetSection("Jwt"))`, plus validation
```csharp
services.AddOptions<JwtOptions>()
    .Bind(configuration.GetSection(JwtOptions.SectionName))
    .ValidateDataAnnotations()
    .Validate(o => { try { o.GetSigningKeyBytes(); return true; } catch (InvalidOperationException) { return false; } },
              "Jwt:SigningKey must be a base64-encoded value of at least 256 bits (32 bytes).")
    .ValidateOnStart();                       // a bad or missing key stops the app at startup
services.AddSingleton<ITokenService, TokenService>();
services.AddScoped<RefreshTokenService>();
```

**Injection into services**
```csharp
public sealed class TokenService : ITokenService
{
    private readonly JwtOptions _options;
    private readonly SigningCredentials _credentials;

    public TokenService(IOptions<JwtOptions> options, IClock clock)
    {
        _options = options.Value;
        _credentials = new SigningCredentials(new SymmetricSecurityKey(_options.GetSigningKeyBytes()), SecurityAlgorithms.HmacSha256);
    }
    // CreateAccessToken uses _options.Issuer, _options.Audience and TimeSpan.FromMinutes(_options.AccessTokenMinutes)
}

public RefreshTokenService(QuotesDbContext db, ITokenService tokens, IClock clock, IOptions<JwtOptions> options, ILogger<RefreshTokenService> logger) { ... }
```
`QuoteOwnerHandler`, `CollectionOwnerHandler` and the endpoints also take `IOptions<JwtOptions>`. The bearer validation for the internal scheme is configured
from the same `IOptions<JwtOptions>`, so tokens are issued and validated with the same key, issuer and audience.

## Where configuration comes from (lowest to highest precedence)
1. `appsettings.json` (defaults)
2. `appsettings.{Environment}.json` (for example `appsettings.Development.json`)
3. User secrets (Development only)
4. Environment variables (`Jwt__AccessTokenMinutes` is the key `Jwt:AccessTokenMinutes`; `__` replaces `:`)
5. Command-line arguments

A later source overrides an earlier one key by key. Test hosts add `UseSetting(...)` values on top, which is how the tests pin their own settings.

**How it is verified**
- `ConfigurationTests.Precedence_...` builds a real host builder (Development) over a temporary folder and checks `Jwt:AccessTokenMinutes`: **15** from
  `appsettings.json`, **30** when `appsettings.Development.json` sets it, **45** when `Jwt__AccessTokenMinutes=45` is also set. It restores the variable afterwards and
  asserts no user-secrets file is among the sources.
- By hand (Azure and OTLP export off, a throwaway database, key and seed user, so existing user secrets are not touched): the login response's `expires_in` was
  **900** with no override and **120** with `Jwt__AccessTokenMinutes=2`.
- `ConfigurationTests.ShippedSettings_...` fails if a `Jwt:SigningKey` is ever added to a committed settings file, and pins the shipped issuer, audience, 15 minutes and 7 days.

## IOptions, IOptionsSnapshot and IOptionsMonitor
| | Lifetime | After the configuration changes | Use it for |
|---|---|---|---|
| `IOptions<T>` | Singleton | Never updates; the value is fixed when first resolved | Settings that must not change while the app runs |
| `IOptionsSnapshot<T>` | Scoped (one value per request) | Re-reads at the start of each request; cannot be injected into a singleton | Per-request settings that may be edited at runtime |
| `IOptionsMonitor<T>` | Singleton | `CurrentValue` is always current; `OnChange` notifies; supports named options | Singletons that must react to changes |

JSON files (including user secrets) are watched (`reloadOnChange`), so editing one changes the configuration. Environment variables are read once at startup.

**Why JWT settings deliberately stay on `IOptions<JwtOptions>`.** `TokenService` is a singleton that builds its signing credentials once, and the JWT bearer
options capture the key, issuer and audience at startup. If these values changed at runtime, tokens could be issued under one key, issuer or lifetime and
validated under another, which would reject valid tokens or accept stale ones. A signing-key change is a deployment with a restart, not a live edit.
No service was added only to show Snapshot or Monitor. The framework already uses the monitor pattern
internally: the JWT bearer handler reads `IOptionsMonitor<JwtBearerOptions>`.

## Secrets (never in Git)
**Local development: user secrets** (stored outside the repository, loaded only in Development; the project already has a `UserSecretsId`):
```bash
cd Day4/piece7/QuotesApi
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 32)"   # only for a fresh machine: setting it again replaces the key
dotnet user-secrets list                                                 # shows values; do not paste its output anywhere
```
Changing the signing key invalidates all existing access tokens.

**Production: Key Vault.** The two Azure hosts use different syntax; neither is configured by this project and no Azure resource was created or changed.

*Azure App Service*: an app setting whose **value** is a Key Vault reference. The platform resolves it with the app's managed identity and the app sees a normal environment variable.
```
Name:  Jwt__SigningKey
Value: @Microsoft.KeyVault(SecretUri=https://<vault-name>.vault.azure.net/secrets/<secret-name>/)
```
The identity needs the *Key Vault Secrets User* role (RBAC vault) on the vault.

*Azure Container Apps*: there is no `@Microsoft.KeyVault(...)` syntax. Define an app **secret** that references the vault secret through an identity, then point an environment variable at the secret:
```bash
az containerapp create ... \
  --secrets "jwt-signing-key=keyvaultref:https://<vault-name>.vault.azure.net/secrets/<secret-name>,identityref:system" \
  --env-vars "Jwt__SigningKey=secretref:jwt-signing-key"
```
(`identityref:` is `system` or the resource ID of a user-assigned identity, which needs *Key Vault Secrets User*.) Both are examples to adapt, not something executed here.

Separately, Task 6's Azure Monitor integration reads one secret (the Application Insights connection string) from Key Vault inside the app (see `AZURE.md`).
That is a different mechanism from the platform references above.

## Tests added (`Quotes.Tests.Integration/Configuration/ConfigurationTests.cs`)
1. Precedence: environment variable over `appsettings.{Environment}.json` over `appsettings.json`.
2. The committed settings contain no signing key and bind to the documented defaults.
