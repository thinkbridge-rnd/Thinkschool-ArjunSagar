using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

[Collection(IntegrationCollection.Name)]
public class DualAuthTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(entra: true);

    public void Dispose() => _factory.Dispose();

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
        Assert.Equal(HttpStatusCode.Created, await PostQuoteAsync(EntraTestAuth.EntraToken()));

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
            await PostQuoteAsync(EntraTestAuth.EntraToken(signWith: EntraTestAuth.OtherRsa)));

    [Fact]
    public async Task Internal_WrongSigningKey_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            key: RandomNumberGenerator.GetBytes(32))));

    // ---- issuers ----

    [Fact]
    public async Task Entra_WrongTenantIssuer_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(EntraTestAuth.EntraToken(
            issuer: "https://login.microsoftonline.com/99999999-9999-9999-9999-999999999999/v2.0")));

    [Fact]
    public async Task Entra_V1StyleIssuer_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(EntraTestAuth.EntraToken(
            issuer: $"https://sts.windows.net/{EntraTestAuth.TenantId}/")));

    [Fact]
    public async Task UnknownIssuer_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), issuer: "https://evil.example")));

    [Fact]
    public async Task Internal_ValidIssuerButSignedWithEntraRsaKey_Rejected()
    {
        // Claims the internal issuer, so it is routed to the HS256-only handler, which refuses RS256.
        var token = EntraTestAuth.EntraToken(issuer: TestAuth.Issuer, audience: TestAuth.Audience);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));
    }

    [Fact]
    public async Task Entra_IssuerButSignedWithHs256_Rejected()
    {
        // Claims the Entra issuer, so it is routed to the RS256-only handler, which refuses HS256.
        var token = TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            issuer: EntraTestAuth.EntraIssuer, audience: EntraTestAuth.ClientId);
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));
    }

    // ---- audiences ----

    [Fact]
    public async Task Entra_WrongAudience_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            await PostQuoteAsync(EntraTestAuth.EntraToken(audience: "some-other-api")));

    [Fact]
    public async Task Internal_WrongAudience_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), audience: "other")));

    [Fact]
    public async Task Internal_TokenWithEntraAudience_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10), audience: EntraTestAuth.ClientId)));

    // ---- lifetime ----

    [Fact]
    public async Task Entra_ExpiredToken_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(EntraTestAuth.EntraToken(
            notBefore: DateTime.UtcNow.AddHours(-1), expires: DateTime.UtcNow.AddSeconds(-5))));

    [Fact]
    public async Task Entra_NotYetValidToken_Rejected() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(EntraTestAuth.EntraToken(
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
            Issuer = EntraTestAuth.EntraIssuer,
            Audience = EntraTestAuth.ClientId,
            Expires = DateTime.UtcNow.AddMinutes(10),
        });
        Assert.Equal(HttpStatusCode.Unauthorized, await PostQuoteAsync(token));
    }
}
