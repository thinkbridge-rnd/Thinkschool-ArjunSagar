using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

/// <summary>
/// The API accepts /api requests from the gateway's managed identity or from a signed-in user; the identity gains no user rights.
/// Tokens are signed with a local key (EntraTestAuth); validation is the application's own.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class GatewayAuthTests : IDisposable
{
    private const string Audience = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string PrincipalId = "bbbbbbbb-0000-0000-0000-000000000002";

    private readonly QuotesApiFactory _root = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly HttpClient _http;

    public GatewayAuthTests()
    {
        _app = _root.WithWebHostBuilder(b =>
        {
            b.UseSetting("Gateway:Required", "true");
            b.UseSetting("Gateway:TenantId", EntraTestAuth.TenantId);
            b.UseSetting("Gateway:Audience", Audience);
            b.UseSetting("Gateway:PrincipalId", PrincipalId);
            b.ConfigureTestServices(s => s.Configure<JwtBearerOptions>(
                GatewayAuthExtensions.Scheme, o => o.Configuration = EntraTestAuth.Configuration()));
        });
        _http = _app.CreateClient();
    }

    public void Dispose()
    {
        _app.Dispose();
        _root.Dispose();
    }

    private static string GatewayToken(string audience = Audience, string? oid = PrincipalId) =>
        EntraTestAuth.EntraToken(audience: audience, scp: null, oid: oid);

    private static HttpRequestMessage Request(HttpMethod method, string url, string? gatewayToken, string? userToken = null, object? body = null)
    {
        var request = TestAuth.Request(method, url, userToken, body);
        if (gatewayToken is not null) request.Headers.Add(GatewayAuthExtensions.TokenHeader, $"Bearer {gatewayToken}");
        return request;
    }

    private async Task AssertRejectedAsync(HttpRequestMessage request, HttpStatusCode expected)
    {
        var response = await _http.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.Contains(GatewayAuthExtensions.RejectedHeader));
    }

    public static TheoryData<string, string> InvalidTokens()
    {
        var now = DateTime.UtcNow;
        return new()
        {
            { "garbage", "not-a-token" },
            { "expired", EntraTestAuth.EntraToken(audience: Audience, oid: PrincipalId, notBefore: now.AddHours(-2), expires: now.AddMinutes(-1)) },
            { "other audience", GatewayToken(audience: EntraTestAuth.ClientId) },
            { "other tenant", EntraTestAuth.EntraToken(issuer: "https://login.microsoftonline.com/99999999-0000-0000-0000-000000000000/v2.0", audience: Audience, oid: PrincipalId) },
            { "v1 issuer", EntraTestAuth.EntraToken(issuer: $"https://sts.windows.net/{EntraTestAuth.TenantId}/", audience: Audience, oid: PrincipalId) },
            { "other signing key", EntraTestAuth.EntraToken(signWith: EntraTestAuth.OtherRsa, audience: Audience, oid: PrincipalId) },
            { "the API's own user token", TestAuth.ValidToken() },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task InvalidGatewayToken_Is401_EvenOnPublicReads(string reason, string token)
    {
        Assert.NotEmpty(reason);
        await AssertRejectedAsync(Request(HttpMethod.Get, "/api/quotes", token), HttpStatusCode.Unauthorized);
        Assert.DoesNotContain(_root.Logs.Entries, e => e.Message.Contains(token)); // never logged
    }

    [Fact]
    public async Task DirectCall_WithoutAValidUserToken_Is401()
    {
        // The last one: a gateway token counts only in its own header.
        foreach (var token in new[] { null, "not-a-token", TestAuth.ExpiredToken(), GatewayToken() })
            foreach (var url in new[] { "/api/quotes", "/api/quotes/1", "/api/collections/1", "/api/collections/1/details" })
            {
                var response = await _http.SendAsync(Request(HttpMethod.Get, url, null, token));
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().Scheme);
                Assert.False(response.Headers.Contains(GatewayAuthExtensions.RejectedHeader));
            }
    }

    [Fact]
    public async Task DirectClient_SignsInAndUsesTheEarlierEndpoints_WithTheSamePolicies()
    {
        using var client = _app.CreateClient(); // no gateway header anywhere
        await client.LoginAsync(_app.Services);

        var created = await client.PostAsJsonAsync("/api/quotes", new { author = "A", text = "T" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var quoteUrl = created.Headers.Location!.OriginalString;
        var quoteId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/quotes")).StatusCode);

        var collection = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites" });
        Assert.Equal(HttpStatusCode.Created, collection.StatusCode);
        var collectionUrl = collection.Headers.Location!.OriginalString;
        Assert.True((await client.PostAsJsonAsync($"{collectionUrl}/items", new { quoteId })).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"{collectionUrl}/details")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{collectionUrl}/items/{quoteId}")).StatusCode);

        var readOnlyUser = TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), subject: "99", scope: null);
        var stranger = TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), subject: "99");
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(Request(HttpMethod.Delete, quoteUrl, null, readOnlyUser))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(Request(HttpMethod.Delete, quoteUrl, null, stranger))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(quoteUrl)).StatusCode);
    }

    [Fact]
    public async Task BadGatewayToken_IsRefused_EvenWithAValidUserToken_AndOnLogin()
    {
        await AssertRejectedAsync(Request(HttpMethod.Get, "/api/quotes", "forged", TestAuth.ValidToken()), HttpStatusCode.Unauthorized);
        await AssertRejectedAsync(Request(HttpMethod.Post, "/api/auth/login", "forged", body: new { email = "a@b.c", password = "x" }), HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("cccccccc-0000-0000-0000-000000000003")]
    [InlineData(null)]
    public async Task ValidTokenOfAnotherCaller_Is403(string? oid) =>
        await AssertRejectedAsync(Request(HttpMethod.Get, "/api/quotes", GatewayToken(oid: oid)), HttpStatusCode.Forbidden);

    [Fact]
    public async Task GatewayToken_AllowsReads_ButGrantsNoWritePermission()
    {
        Assert.Equal(HttpStatusCode.OK, (await _http.SendAsync(Request(HttpMethod.Get, "/api/quotes", GatewayToken()))).StatusCode);

        var body = new { author = "A", text = "T" };
        var anonymous = await _http.SendAsync(Request(HttpMethod.Post, "/api/quotes", GatewayToken(), body: body));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.False(anonymous.Headers.Contains(GatewayAuthExtensions.RejectedHeader)); // the user is missing, not the gateway

        var readOnlyUser = TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), scope: null);
        var forbidden = await _http.SendAsync(Request(HttpMethod.Post, "/api/quotes", GatewayToken(), readOnlyUser, body));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.False(forbidden.Headers.Contains(GatewayAuthExtensions.RejectedHeader));
    }

    [Fact]
    public async Task ThroughTheGateway_UsersStillOwnTheirQuotes()
    {
        async Task<string> SignInAsync(string email)
        {
            await TestAuth.SeedUserAsync(_app.Services, email);
            var login = await _http.SendAsync(Request(HttpMethod.Post, "/api/auth/login", GatewayToken(), body: new { email, password = TestAuth.Password }));
            return (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString()!;
        }

        var owner = await SignInAsync("owner@example.com");
        var other = await SignInAsync("other@example.com");

        var created = await _http.SendAsync(Request(HttpMethod.Post, "/api/quotes", GatewayToken(), owner, new { author = "A", text = "T" }));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var url = created.Headers.Location!.OriginalString;

        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(Request(HttpMethod.Delete, url, GatewayToken(), other))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await _http.SendAsync(Request(HttpMethod.Delete, url, GatewayToken(), owner))).StatusCode);
    }

    [Fact]
    public async Task Health_StaysOpen() =>
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/health")).StatusCode);

    [Fact]
    public void Production_WithoutGatewaySettings_DoesNotStart()
    {
        // A forgotten setting must not silently publish an unprotected API.
        using var app = _root.WithWebHostBuilder(b => b.UseEnvironment("Production"));
        Assert.Contains("Gateway:TenantId", Assert.Throws<OptionsValidationException>(() => app.CreateClient()).Message);
    }
}
