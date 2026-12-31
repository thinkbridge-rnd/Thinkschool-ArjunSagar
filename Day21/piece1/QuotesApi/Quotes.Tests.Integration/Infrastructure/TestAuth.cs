using Microsoft.AspNetCore.Hosting;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// Test-only auth setup. The signing key is random per test run, so no key is ever committed.
/// Tests exercise the real authentication middleware; nothing is bypassed.
/// </summary>
public static class TestAuth
{
    public const string Issuer = "Quotes.Tests.Integration";
    public const string Audience = "Quotes.Tests.Integration.Clients";
    public const string Email = "tester@example.com";
    public const string Password = "Test-Password-123!";
    public const string QuotesWrite = "quotes.write";

    public static readonly byte[] SigningKey = RandomNumberGenerator.GetBytes(32);

    public static void Configure(IWebHostBuilder builder, string connectionString)
    {
        builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:SigningKey", Convert.ToBase64String(SigningKey));
        builder.UseSetting("Jwt:AccessTokenMinutes", "15");
    }

    /// <summary>Users are seeded WITH write permission by default so pre-existing tests keep exercising their own behaviour.</summary>
    public static async Task SeedUserAsync(
        IServiceProvider services, string email = Email, string password = Password, bool canEditQuotes = true)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        if (await db.Users.AnyAsync(u => u.Email == email)) return;
        db.Users.Add(new User { Email = email, PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, 4), CanEditQuotes = canEditQuotes });
        await db.SaveChangesAsync();
    }

    /// <summary>Seeds the test user, logs in through the real endpoint and returns the client with a bearer header.</summary>
    public static async Task<HttpClient> LoginAsync(
        this HttpClient http, IServiceProvider services, string email = Email, bool canEditQuotes = true)
    {
        await SeedUserAsync(services, email, canEditQuotes: canEditQuotes);
        var res = await http.PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        res.EnsureSuccessStatusCode();
        var token = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    public static string CreateToken(
        DateTime notBefore,
        DateTime expires,
        byte[]? key = null,
        string issuer = Issuer,
        string audience = Audience,
        string algorithm = SecurityAlgorithms.HmacSha256,
        string subject = "1",
        string? scope = QuotesWrite,
        IEnumerable<Claim>? extraClaims = null) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            NotBefore = notBefore,
            Expires = expires,
            Subject = new ClaimsIdentity(
                new[] { new Claim("sub", subject) }
                    .Concat(scope is null ? Array.Empty<Claim>() : new[] { new Claim("scope", scope) })
                    .Concat(extraClaims ?? Array.Empty<Claim>())),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key ?? SigningKey), algorithm),
        });

    public static string ExpiredToken() =>
        CreateToken(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddMinutes(-1));

    public static string ValidToken() =>
        CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10));

    public static HttpRequestMessage Request(HttpMethod method, string url, string? token, object? body = null)
    {
        var req = new HttpRequestMessage(method, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return req;
    }

    public static DateTimeOffset NowTruncatedToSecond()
    {
        var now = DateTimeOffset.UtcNow;
        return new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, TimeSpan.Zero);
    }
}
