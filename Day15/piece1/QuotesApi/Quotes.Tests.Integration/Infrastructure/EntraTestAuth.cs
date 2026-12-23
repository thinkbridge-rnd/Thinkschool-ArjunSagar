using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Quotes.Tests.Integration;

/// <summary>
/// Simulated Microsoft Entra ID. A locally generated RSA key is injected as the scheme's static OIDC
/// configuration (see <see cref="QuotesApiFactory"/>), so no test reaches Microsoft's network.
/// The RSA keys are immutable key material shared only for signing; they hold no application state.
/// </summary>
public static class EntraTestAuth
{
    public const string TenantId = "11111111-2222-3333-4444-555555555555";
    public const string ClientId = "66666666-7777-8888-9999-000000000000";
    public const string EntraIssuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private const string KeyId = "test-entra-key";

    /// <summary>Default test token holds the existing delegated scope plus the new write scope.</summary>
    public const string DefaultScp = "quotes.access quotes.write";

    public static readonly RSA EntraRsa = RSA.Create(2048);
    public static readonly RSA OtherRsa = RSA.Create(2048);

    /// <summary>Static OIDC configuration: the handler never downloads discovery metadata or keys.</summary>
    public static OpenIdConnectConfiguration Configuration()
    {
        var config = new OpenIdConnectConfiguration { Issuer = EntraIssuer };
        config.SigningKeys.Add(new RsaSecurityKey(EntraRsa.ExportParameters(false)) { KeyId = KeyId });
        return config;
    }

    public static string EntraToken(
        RSA? signWith = null,
        string issuer = EntraIssuer,
        string audience = ClientId,
        DateTime? notBefore = null,
        DateTime? expires = null,
        string algorithm = SecurityAlgorithms.RsaSha256,
        string? scp = DefaultScp,
        string? oid = "entra-oid",
        IEnumerable<Claim>? extraClaims = null,
        string sub = "entra-subject")
    {
        // The RSA keys are shared statics and RSA instances are not safe for concurrent signing
        // (observed as intermittent 401s once two test classes mint Entra tokens in parallel).
        lock (SigningLock)
            return CreateEntraToken(signWith, issuer, audience, notBefore, expires, algorithm, scp, oid, extraClaims, sub);
    }

    private static readonly object SigningLock = new();

    private static string CreateEntraToken(
        RSA? signWith, string issuer, string audience, DateTime? notBefore, DateTime? expires,
        string algorithm, string? scp, string? oid, IEnumerable<Claim>? extraClaims, string sub) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = notBefore ?? DateTime.UtcNow.AddMinutes(-1),
            Expires = expires ?? DateTime.UtcNow.AddMinutes(10),
            Subject = new ClaimsIdentity(
                new[] { new Claim("sub", sub) }
                    .Concat(scp is null ? Array.Empty<Claim>() : new[] { new Claim("scp", scp) })
                    .Concat(oid is null ? Array.Empty<Claim>() : new[] { new Claim("oid", oid) })
                    .Concat(extraClaims ?? Array.Empty<Claim>())),
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(signWith ?? EntraRsa) { KeyId = KeyId }, algorithm),
        });
}
