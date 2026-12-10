using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Data;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public sealed class AuthApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"quotes-auth-{Guid.NewGuid():N}.db");

    public FakeClock Clock { get; } = new(TestAuth.NowTruncatedToSecond());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestAuth.Configure(builder, _dbPath);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(Clock);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}

public class AuthApiTests : IClassFixture<AuthApiFactory>
{
    private readonly AuthApiFactory _factory;

    public AuthApiTests(AuthApiFactory factory) => _factory = factory;

    private static readonly object NewQuote = new { author = "A", text = "Hello" };

    private async Task<HttpResponseMessage> LoginRawAsync(string? email, string? password)
    {
        await TestAuth.SeedUserAsync(_factory.Services);
        return await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password });
    }

    // ---- login ----

    [Fact]
    public async Task Login_Success_ReturnsTokens_AndValidHs256Jwt()
    {
        // Mixed case + whitespace in the email is normalised.
        var res = await LoginRawAsync("  Tester@Example.COM ", TestAuth.Password);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(900, body.GetProperty("expires_in").GetInt32());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("refresh_token").GetString()));

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(body.GetProperty("access_token").GetString());
        Assert.Equal("HS256", jwt.Header.Alg);
        Assert.Equal(TestAuth.Issuer, jwt.Issuer);
        Assert.Contains(TestAuth.Audience, jwt.Audiences);
        Assert.Equal(_factory.Clock.UtcNow.UtcDateTime, jwt.ValidFrom);
        Assert.Equal(_factory.Clock.UtcNow.UtcDateTime.AddMinutes(15), jwt.ValidTo);
    }

    [Fact]
    public async Task Login_RefreshTokens_AreRandom()
    {
        var a = (await (await LoginRawAsync(TestAuth.Email, TestAuth.Password)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refresh_token").GetString();
        var b = (await (await LoginRawAsync(TestAuth.Email, TestAuth.Password)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("refresh_token").GetString();

        Assert.NotEqual(a, b);
        Assert.True(a!.Length >= 43); // 32 bytes, base64url
    }

    [Theory]
    [InlineData("tester@example.com", "wrong-password")]
    [InlineData("nobody@example.com", "Test-Password-123!")]
    public async Task Login_BadCredentials_Returns401(string email, string password)
    {
        var res = await LoginRawAsync(email, password);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.DoesNotContain("access_token", await res.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("", "x", "email")]
    [InlineData("a@b.c", "", "password")]
    public async Task Login_MissingFields_ReturnsValidationProblem(string email, string password, string field)
    {
        var res = await LoginRawAsync(email, password);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Users_EmailIsUnique_AndPasswordIsStoredHashed()
    {
        await TestAuth.SeedUserAsync(_factory.Services);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var user = await db.Users.SingleAsync(u => u.Email == TestAuth.Email);
        Assert.NotEqual(TestAuth.Password, user.PasswordHash);
        Assert.StartsWith("$2", user.PasswordHash);

        db.Users.Add(new Models.User { Email = TestAuth.Email, PasswordHash = "x" });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    // ---- protected endpoints ----

    [Fact]
    public async Task Post_And_Delete_WithoutToken_Return401()
    {
        var http = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/quotes", NewQuote)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.DeleteAsync("/api/quotes/1")).StatusCode);
    }

    [Fact]
    public async Task ValidToken_AllowsCreate_Returns201_ThenDelete_Returns204()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        var create = await http.PostAsJsonAsync("/api/quotes", NewQuote);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var id = (await create.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        Assert.Equal($"/api/quotes/{id}", create.Headers.Location!.OriginalString);

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/quotes/{id}")).StatusCode);
    }

    [Fact]
    public async Task ValidToken_InvalidBody_StillReturnsValidationProblem()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await http.PostAsJsonAsync("/api/quotes", new { author = " ", text = "" })).StatusCode);
    }

    [Fact]
    public async Task ExpiredToken_Returns401()
    {
        var http = _factory.CreateClient();
        var res = await http.SendAsync(TestAuth.Request(HttpMethod.Post, "/api/quotes", TestAuth.ExpiredToken(), NewQuote));

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Contains("expired", res.Headers.WwwAuthenticate.ToString());
    }

    [Fact]
    public async Task Token_ExpiredOneSecondAgo_IsRejected_WithZeroSkew()
    {
        // Zero skew: even 1s past expiry is rejected.
        var now = DateTime.UtcNow;
        var token = TestAuth.CreateToken(now.AddMinutes(-15), now.AddSeconds(-1));
        var res = await _factory.CreateClient().SendAsync(TestAuth.Request(HttpMethod.Delete, "/api/quotes/1", token));

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task Token_WithWrongKey_WrongIssuer_WrongAudience_Returns401()
    {
        var http = _factory.CreateClient();
        var nb = DateTime.UtcNow.AddMinutes(-1);
        var exp = DateTime.UtcNow.AddMinutes(10);

        var tokens = new[]
        {
            TestAuth.CreateToken(nb, exp, key: new byte[32]),
            TestAuth.CreateToken(nb, exp, issuer: "someone-else"),
            TestAuth.CreateToken(nb, exp, audience: "other-audience"),
            TestAuth.CreateToken(nb, exp, key: TestAuth.SigningKey.Concat(TestAuth.SigningKey).ToArray(), algorithm: SecurityAlgorithms.HmacSha512),
        };

        foreach (var token in tokens)
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await http.SendAsync(TestAuth.Request(HttpMethod.Post, "/api/quotes", token, NewQuote))).StatusCode);
    }

    [Fact]
    public async Task UnsignedToken_Returns401()
    {
        var unsigned = new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = TestAuth.Issuer,
                Audience = TestAuth.Audience,
                Expires = DateTime.UtcNow.AddMinutes(10),
            });

        var res = await _factory.CreateClient()
            .SendAsync(TestAuth.Request(HttpMethod.Post, "/api/quotes", unsigned, NewQuote));

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // ---- public endpoints ----

    [Fact]
    public async Task Get_Endpoints_ArePublic()
    {
        var authed = await _factory.CreateClient().LoginAsync(_factory.Services);
        var id = (await (await authed.PostAsJsonAsync("/api/quotes", NewQuote)).Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var anon = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/api/quotes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync($"/api/quotes/{id}")).StatusCode);
    }
}
