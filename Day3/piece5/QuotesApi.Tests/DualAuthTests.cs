using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Extensions;

namespace QuotesApi.Tests;

/// <summary>
/// Dual authentication (internal HS256 + Entra RS256). Entra is simulated: a locally generated RSA key
/// is injected as the scheme's static OIDC configuration, so no test reaches Microsoft's network.
/// </summary>
public sealed class DualAuthFactory : WebApplicationFactory<Program>
{
    public const string TenantId = "11111111-2222-3333-4444-555555555555";
    public const string ClientId = "66666666-7777-8888-9999-000000000000";
    public const string EntraIssuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    private const string KeyId = "test-entra-key";

    /// <summary>Default test token holds the existing delegated scope plus the new write scope.</summary>
    public const string DefaultScp = "quotes.access quotes.write";
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"quotes-dual-{Guid.NewGuid():N}.db");

    public static readonly RSA EntraRsa = RSA.Create(2048);
    public static readonly RSA OtherRsa = RSA.Create(2048);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestAuth.Configure(builder, _dbPath);
        builder.UseSetting("Entra:TenantId", TenantId);
        builder.UseSetting("Entra:ClientId", ClientId);

        builder.ConfigureServices(s =>
            s.Configure<JwtBearerOptions>(AuthSchemes.Entra, o =>
            {
                // A static configuration means the handler never downloads discovery metadata or keys.
                var config = new OpenIdConnectConfiguration { Issuer = EntraIssuer };
                config.SigningKeys.Add(new RsaSecurityKey(EntraRsa.ExportParameters(false)) { KeyId = KeyId });
                o.Configuration = config;
            }));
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

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}

public class DualAuthTests : IClassFixture<DualAuthFactory>
{
    private readonly DualAuthFactory _factory;

    public DualAuthTests(DualAuthFactory factory) => _factory = factory;

    private static readonly object NewQuote = new { author = "A", text = "Hello" };

    private async Task<HttpStatusCode> PostQuoteAsync(string? token)
    {
        var res = await _factory.CreateClient()
            .SendAsync(TestAuth.Request(HttpMethod.Post, "/api/quotes", token, NewQuote));
        return res.StatusCode;
    }

    // ---- valid tokens ----

    [Fact]
    public async Task ValidInternalToken_IsAccepted() =>
        Assert.Equal(HttpStatusCode.Created, await PostQuoteAsync(TestAuth.ValidToken()));

    [Fact]
    public async Task ValidEntraToken_IsAccepted() =>
        Assert.Equal(HttpStatusCode.Created, await PostQuoteAsync(DualAuthFactory.EntraToken()));

    [Fact]
    public async Task PublicEndpoints_StillAnonymous()
    {
        var res = await _factory.CreateClient().GetAsync("/api/quotes");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    // ---- invalid signatures ----

    [Fact]
    public async Task Entra_WrongSigningKey_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            await PostQuoteAsync(DualAuthFactory.EntraToken(signWith: DualAuthFactory.OtherRsa)));

    [Fact]
    public async Task Internal_WrongSigningKey_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            key: RandomNumberGenerator.GetBytes(32))));

    // ---- issuers ----

    [Fact]
    public async Task Entra_WrongTenantIssuer_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(DualAuthFactory.EntraToken(
            issuer: "https://login.microsoftonline.com/99999999-9999-9999-9999-999999999999/v2.0")));

    [Fact]
    public async Task Entra_V1StyleIssuer_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(DualAuthFactory.EntraToken(
            issuer: $"https://sts.windows.net/{DualAuthFactory.TenantId}/")));

    [Fact]
    public async Task UnknownIssuer_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), issuer: "https://evil.example")));

    [Fact]
    public async Task Internal_ValidIssuerButSignedWithEntraRsaKey_Rejected()
    {
        // Claims the internal issuer, so it is routed to the HS256-only handler, which refuses RS256.
        var token = DualAuthFactory.EntraToken(issuer: TestAuth.Issuer, audience: TestAuth.Audience);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));
    }

    [Fact]
    public async Task Entra_IssuerButSignedWithHs256_Rejected()
    {
        // Claims the Entra issuer, so it is routed to the RS256-only handler, which refuses HS256.
        var token = TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            issuer: DualAuthFactory.EntraIssuer, audience: DualAuthFactory.ClientId);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));
    }

    // ---- audiences ----

    [Fact]
    public async Task Entra_WrongAudience_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            await PostQuoteAsync(DualAuthFactory.EntraToken(audience: "some-other-api")));

    [Fact]
    public async Task Internal_WrongAudience_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), audience: "other")));

    [Fact]
    public async Task Internal_TokenWithEntraAudience_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), audience: DualAuthFactory.ClientId)));

    // ---- lifetime ----

    [Fact]
    public async Task Entra_ExpiredToken_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(DualAuthFactory.EntraToken(
            notBefore: DateTime.UtcNow.AddHours(-1), expires: DateTime.UtcNow.AddSeconds(-5))));

    [Fact]
    public async Task Entra_NotYetValidToken_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(DualAuthFactory.EntraToken(
            notBefore: DateTime.UtcNow.AddMinutes(5), expires: DateTime.UtcNow.AddMinutes(10))));

    [Fact]
    public async Task Internal_ExpiredToken_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.ExpiredToken()));

    // ---- malformed input must be a clean 401, never a 500 ----

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("a.b.c")]
    [InlineData("....")]
    [InlineData("eyJhbGciOiJub25lIn0.e30.")]
    [InlineData("eyJ.eyJ.sig")]
    [InlineData("%%%.%%%.%%%")]
    public async Task MalformedToken_Returns401(string? token) =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));

    [Fact]
    public async Task OversizedToken_Returns401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(new string('a', 400_000)));

    [Fact]
    public async Task NonBearerScheme_Returns401()
    {
        var req = TestAuth.Request(HttpMethod.Post, "/api/quotes", null, NewQuote);
        req.Headers.TryAddWithoutValidation("Authorization", "Basic dXNlcjpwYXNz");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _factory.CreateClient().SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task UnsignedTokenClaimingEntraIssuer_Rejected()
    {
        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = DualAuthFactory.EntraIssuer,
            Audience = DualAuthFactory.ClientId,
            Expires = DateTime.UtcNow.AddMinutes(10),
        });
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));
    }
}
