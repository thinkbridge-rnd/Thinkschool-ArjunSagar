using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using QuotesApi.Data;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

/// <summary>The optional demo account and quotes (Demo:Email / Demo:PasswordHash).</summary>
[Collection(IntegrationCollection.Name)]
public class DemoDataTests : IDisposable
{
    private const string Email = "demo@example.com";
    private const string Password = "Demo-Password-123!";
    private static readonly string Hash = BCrypt.Net.BCrypt.HashPassword(Password, 11);

    private readonly QuotesApiFactory _factory = new();
    private readonly HttpClient _http;

    public DemoDataTests() => _http = _factory.CreateClient();

    public void Dispose() => _factory.Dispose();

    private Task SeedAsync(string? email, string? hash) =>
        DemoDataExtensions.SeedDemoDataAsync(_factory.Services,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Demo:Email"] = email, ["Demo:PasswordHash"] = hash }).Build(),
            NullLogger.Instance);

    private async Task<T> DbAsync<T>(Func<QuotesDbContext, Task<T>> query)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    [Fact]
    public async Task NotConfigured_CreatesNothing()
    {
        await SeedAsync(null, null);
        Assert.Equal(0, await DbAsync(db => db.Users.CountAsync()));
        Assert.Equal(0, await DbAsync(db => db.Quotes.CountAsync()));
    }

    public static TheoryData<string?, string?> InvalidSettings() => new()
    {
        { Email, null },
        { null, Hash },
        { Email, Password }, // a plain password by mistake
        { Email, BCrypt.Net.BCrypt.HashPassword(Password, 4) },
    };

    [Theory]
    [MemberData(nameof(InvalidSettings))]
    public async Task InvalidSettings_StopTheStart_WithoutRevealingTheValue(string? email, string? hash)
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(email, hash));
        Assert.DoesNotContain(Password, error.ToString());
        Assert.Equal(0, await DbAsync(db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task Configured_DemoUserCanSignIn_AndOwnsTheQuotes()
    {
        await SeedAsync(Email, Hash);

        var login = await _http.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString();
        var quotes = (await _http.GetFromJsonAsync<JsonElement[]>("/api/quotes?page=1&size=100"))!;
        Assert.Equal(12, quotes.Length); // more than one page in the app

        var delete = await _http.SendAsync(TestAuth.Request(HttpMethod.Delete, $"/api/quotes/{quotes[0].GetProperty("id")}", token));
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    [Fact]
    public async Task Restart_ChangesNothing()
    {
        await SeedAsync(Email, Hash);
        await DbAsync(db => db.Users.ExecuteUpdateAsync(u => u.SetProperty(x => x.CanEditQuotes, false)));
        await DbAsync(db => db.Quotes.ExecuteUpdateAsync(q => q.SetProperty(x => x.IsDeleted, true)));

        await SeedAsync(Email, Hash);

        Assert.False((await DbAsync(db => db.Users.SingleAsync())).CanEditQuotes);
        Assert.Equal(0, await DbAsync(db => db.Quotes.CountAsync()));
    }
}
