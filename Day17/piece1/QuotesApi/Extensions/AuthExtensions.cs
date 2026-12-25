using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Authorization;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class AuthSchemes
{
    /// <summary>Policy scheme: only routes each request to one of the two validating handlers.</summary>
    public const string Smart = "Smart";
    public const string Internal = "Internal";
    public const string Entra = "Entra";
}

public static class AuthExtensions
{
    private static readonly JsonWebTokenHandler TokenReader = new();

    public static IServiceCollection AddJwtAuth(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(o =>
            {
                try { o.GetSigningKeyBytes(); return true; }
                catch (InvalidOperationException) { return false; }
            }, "Jwt:SigningKey must be a base64-encoded value of at least 256 bits (32 bytes).")
            .ValidateOnStart();

        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<RefreshTokenService>();

        services.AddOptions<EntraOptions>()
            .Bind(configuration.GetSection(EntraOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(
                o => Guid.TryParseExact(o.TenantId, "D", out _) && Guid.TryParseExact(o.ClientId, "D", out _),
                "Entra:TenantId and Entra:ClientId must be GUIDs.")
            .ValidateOnStart();

        // The named, resilient HttpClient the Entra handler uses to download the OIDC metadata and signing keys.
        services.AddEntraBackchannelClient();

        services.AddAuthentication(AuthSchemes.Smart)
            .AddPolicyScheme(AuthSchemes.Smart, displayName: null, policy =>
                policy.ForwardDefaultSelector = SelectScheme)
            .AddJwtBearer(AuthSchemes.Internal, _ => { })
            .AddJwtBearer(AuthSchemes.Entra, _ => { });

        // Configured via IOptions so the validated options are the single source of truth.
        services.AddOptions<JwtBearerOptions>(AuthSchemes.Internal)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                var o = jwt.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(o.GetSigningKeyBytes()),
                    RequireSignedTokens = true,
                    ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                    ValidateIssuer = true,
                    ValidIssuer = o.Issuer,
                    ValidateAudience = true,
                    ValidAudience = o.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.Zero,
                };
            });

        // Signing keys come from the tenant's OIDC discovery metadata (fetched and refreshed by
        // the handler). Only RS256 and only this tenant's v2.0 issuer are accepted.
        services.AddOptions<JwtBearerOptions>(AuthSchemes.Entra)
            .Configure<IOptions<EntraOptions>, IHttpClientFactory>((bearer, entra, httpClients) =>
            {
                var o = entra.Value;
                bearer.Authority = o.Authority;
                bearer.MapInboundClaims = false;

                // Metadata and signing keys are downloaded through the resilient client. Validation settings below are unchanged
                // (RequireHttpsMetadata stays true). The handler caches what it downloaded, so a short outage does not affect
                // tokens validated against cached keys; a failed download fails closed (401), never accepting an unvalidated token.
                bearer.Backchannel = httpClients.CreateClient(EntraBackchannel.ClientName);

                // Runs only after signature, issuer, audience and lifetime are validated.
                bearer.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        if (context.Principal?.Identity is ClaimsIdentity identity)
                            Scopes.NormalizeEntraScopes(identity);

                        return Task.CompletedTask;
                    }
                };
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
                    ValidateIssuer = true,
                    ValidIssuer = o.Authority,
                    ValidateAudience = true,
                    ValidAudience = o.ClientId,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.Zero,
                };
            });

        // Named policies (never direct role checks). The ownership handler is resolved from DI.
        services.AddAuthorization(options => options.AddQuotePolicies());
        services.AddSingleton<IAuthorizationHandler, QuoteOwnerHandler>();
        services.AddSingleton<IAuthorizationHandler, CollectionOwnerHandler>();

        return services;
    }

    /// <summary>
    /// Routes a request to a handler by the token's UNVALIDATED issuer. This is a routing hint
    /// only: the chosen handler independently validates signature, issuer, audience and lifetime.
    /// Anything unreadable or unknown goes to the internal handler, which rejects it.
    /// </summary>
    private static string SelectScheme(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";

        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return AuthSchemes.Internal;

        var token = header[prefix.Length..].Trim();

        try
        {
            if (!TokenReader.CanReadToken(token))
                return AuthSchemes.Internal;

            var issuer = TokenReader.ReadJsonWebToken(token).Issuer;
            var entra = context.RequestServices.GetRequiredService<IOptions<EntraOptions>>().Value;

            return string.Equals(issuer, entra.Authority, StringComparison.Ordinal)
                ? AuthSchemes.Entra
                : AuthSchemes.Internal;
        }
        catch (Exception)
        {
            // Malformed token (bad base64/JSON etc.): never fail routing; the internal handler returns 401.
            return AuthSchemes.Internal;
        }
    }

    /// <summary>
    /// Development only: creates a test user from configuration (Seed:Email / Seed:Password,
    /// kept in user secrets). Does nothing if unset or if the user already exists.
    /// Write permission is granted only if Seed:CanEditQuotes is explicitly true, and only at creation:
    /// an existing user is never modified, so a revoked permission is not silently restored.
    /// </summary>
    public static Task SeedDevUserAsync(this WebApplication app) =>
        SeedDevUserAsync(app.Services, app.Configuration, app.Environment, app.Logger);

    // The logic takes its inputs explicitly (instead of a WebApplication) so tests can supply their own
    // environment and configuration without depending on the machine's user secrets.
    internal static async Task SeedDevUserAsync(
        IServiceProvider services, IConfiguration configuration, IHostEnvironment environment, ILogger logger)
    {
        if (!environment.IsDevelopment())
            return;

        var email = configuration["Seed:Email"]?.Trim().ToLowerInvariant();
        var password = configuration["Seed:Password"];

        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(password))
            return;

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        if (await db.Users.AnyAsync(u => u.Email == email))
            return;

        db.Users.Add(new User
        {
            Email = email,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            CanEditQuotes = configuration.GetValue<bool>("Seed:CanEditQuotes")
        });
        await db.SaveChangesAsync();

        logger.LogInformation("Seeded development user {Email}", email);
    }
}
