using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Data;
using QuotesApi.Extensions;

namespace QuotesGateway.Tests;

/// <summary>
/// The real gateway in front of the real QuotesApi, with the settings of the deployment (Production, demo data, SQLite file).
/// Only Microsoft Entra ID is simulated: tokens are signed with a local key instead of being issued to a managed identity.
/// </summary>
public sealed class EndToEndTests : IDisposable
{
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string PrincipalId = "bbbbbbbb-0000-0000-0000-000000000002";
    private const string Email = "demo@example.com";
    private const string Password = "Demo-Password-123!";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly string _database = Path.Combine(Path.GetTempPath(), $"quotes-e2e-{Guid.NewGuid():N}.db");
    private readonly WebApplicationFactory<QuotesDbContext> _api;
    private string _callerObjectId = PrincipalId;

    public EndToEndTests() =>
        _api = new WebApplicationFactory<QuotesDbContext>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_database};Pooling=False");
            b.UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            b.UseSetting("Gateway:TenantId", TenantId);
            b.UseSetting("Gateway:Audience", GatewayFactory.Audience);
            b.UseSetting("Gateway:PrincipalId", PrincipalId);
            b.UseSetting("Demo:Email", Email);
            b.UseSetting("Demo:PasswordHash", BCrypt.Net.BCrypt.HashPassword(Password, 11));
            b.ConfigureTestServices(s => s.Configure<JwtBearerOptions>(GatewayAuthExtensions.Scheme, o =>
            {
                o.Configuration = new OpenIdConnectConfiguration();
                o.Configuration.SigningKeys.Add(new RsaSecurityKey(_rsa));
            }));
        });

    public void Dispose()
    {
        _api.Dispose();
        _rsa.Dispose();
        File.Delete(_database);
    }

    private string CreateToken() => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = $"https://login.microsoftonline.com/{TenantId}/v2.0",
        Audience = GatewayFactory.Audience,
        Expires = DateTime.UtcNow.AddMinutes(10),
        Subject = new ClaimsIdentity([new Claim("oid", _callerObjectId)]),
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa), SecurityAlgorithms.RsaSha256),
    });

    [Fact]
    public async Task TheAppsWholeJourney_WorksOnlyThroughTheGateway()
    {
        using var direct = _api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await direct.GetAsync("/api/quotes")).StatusCode);

        await using var gateway = new GatewayFactory(_api.Server.CreateHandler(), new FakeCredential(CreateToken));
        using var http = gateway.CreateClient();

        var page2 = await http.GetFromJsonAsync<JsonElement[]>("/api/quotes?page=2&size=10");
        Assert.Equal(2, page2!.Length);

        var quote = new { author = "Ada", text = "New" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/quotes", quote)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/auth/login", new { email = Email, password = "wrong" })).StatusCode);

        var login = await (await http.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password })).Content.ReadFromJsonAsync<JsonElement>();
        var logout = await http.PostAsJsonAsync("/api/auth/logout", new { refresh_token = login.GetProperty("refresh_token").GetString() });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.GetProperty("access_token").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/quotes", new { author = "", text = "" })).StatusCode);
        var created = await http.PostAsJsonAsync("/api/quotes", quote);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(created.Headers.Location)).StatusCode);

        _callerObjectId = Guid.NewGuid().ToString(); // a valid token of some other identity
        Assert.Equal(HttpStatusCode.BadGateway, (await http.GetAsync("/api/quotes")).StatusCode);
    }
}
