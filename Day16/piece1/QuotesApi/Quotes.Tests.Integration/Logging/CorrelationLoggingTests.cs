using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Repositories;

namespace Quotes.Tests.Integration;

/// <summary>
/// Every log line written while a request is handled carries that request's TraceId, as a structured property.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class CorrelationLoggingTests : IDisposable
{
    // A file database: the concurrency test needs several independent connections.
    private readonly QuotesApiFactory _factory = new(useFileDatabase: true);

    public void Dispose() => _factory.Dispose();

    private static bool IsRequestCompleted(CapturedLog e) =>
        (string?)e.State["{OriginalFormat}"] is { } t && t.StartsWith("HTTP {RequestMethod} {RequestPath} responded {StatusCode}");

    private IEnumerable<CapturedLog> CompletedRequests(string method, string path) =>
        _factory.Logs.Entries.Where(e => IsRequestCompleted(e)
            && (string?)e.State["RequestMethod"] == method && (string?)e.State["RequestPath"] == path);

    private async Task<(HttpClient http, int quoteId)> CreateQuoteAsync(HttpClient http)
    {
        var res = await http.PostAsJsonAsync("/api/quotes", new { author = "A", text = "Hello" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (http, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task OneRequest_ItsApplicationLogAndItsCompletionLine_ShareTheSameStructuredTraceId()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        var (_, id) = await CreateQuoteAsync(http); // the application log is written AFTER awaited database work

        var created = Assert.Single(_factory.Logs.Entries, e => e.State.TryGetValue("QuoteId", out var q) && Equals(q, id));
        var completed = Assert.Single(CompletedRequests("POST", "/api/quotes"));
        Assert.False(string.IsNullOrEmpty(created.TraceId));
        Assert.Equal(created.TraceId, completed.TraceId);
        Assert.Equal(201, completed.State["StatusCode"]);
        // Properties are real key/value pairs, not text inside one string.
        Assert.Equal("Created quote with ID {QuoteId}", created.State["{OriginalFormat}"]);
        Assert.IsType<int>(created.State["QuoteId"]);
    }

    [Fact]
    public async Task ConcurrentRequests_EachGetTheirOwnTraceId_AndNeverShareOrLoseIt()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ => (await CreateQuoteAsync(http)).quoteId));

        var created = _factory.Logs.Entries.Where(e => e.State.TryGetValue("QuoteId", out var q) && ids.Contains((int)q!)).ToList();
        Assert.Equal(8, created.Count);
        Assert.Equal(8, created.Select(c => c.TraceId).Distinct().Count()); // none shared
        Assert.All(created, c => Assert.False(string.IsNullOrEmpty(c.TraceId))); // none lost across awaits
        var completed = CompletedRequests("POST", "/api/quotes").ToList();
        Assert.Equal(created.Select(c => c.TraceId).Order(), completed.Select(c => c.TraceId).Order()); // each request's two lines pair up
    }

    [Fact]
    public async Task RejectedByAuthentication_StillLogsTheRequestWithATraceId()
    {
        // Proves the correlation middleware runs before authentication.
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/quotes", new { author = "A", text = "No token" });

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        var completed = Assert.Single(CompletedRequests("POST", "/api/quotes"));
        Assert.False(string.IsNullOrEmpty(completed.TraceId));
        Assert.Equal(401, completed.State["StatusCode"]);
    }

    [Fact]
    public async Task UnhandledException_ErrorLogAndCompletionLine_ShareTheTraceId()
    {
        using var factory = new QuotesApiFactory(configureServices: s =>
        {
            s.RemoveAll<IQuoteRepository>();
            s.AddScoped<IQuoteRepository, ThrowingQuoteRepository>();
        });

        var res = await factory.CreateClient().GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        var error = Assert.Single(factory.Logs.Entries, e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error && !IsRequestCompleted(e));
        var completed = Assert.Single(factory.Logs.Entries, IsRequestCompleted);
        Assert.False(string.IsNullOrEmpty(error.TraceId));
        Assert.Equal(error.TraceId, completed.TraceId);
        Assert.Equal(500, completed.State["StatusCode"]);
    }

    [Fact]
    public async Task LoginRefreshAndCreate_NeverLogPasswordsTokensOrTheSigningKey()
    {
        var http = _factory.CreateClient();
        await TestAuth.SeedUserAsync(_factory.Services);
        var login = await (await http.PostAsJsonAsync("/api/auth/login", new { email = TestAuth.Email, password = TestAuth.Password }))
            .Content.ReadFromJsonAsync<JsonElement>();
        var access = login.GetProperty("access_token").GetString()!;
        var refresh = login.GetProperty("refresh_token").GetString()!;
        var rotated = await (await http.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refresh }))
            .Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rotated.GetProperty("access_token").GetString());
        await CreateQuoteAsync(http);

        var secrets = new[]
        {
            TestAuth.Password, access, refresh, rotated.GetProperty("refresh_token").GetString()!,
            rotated.GetProperty("access_token").GetString()!, Convert.ToBase64String(TestAuth.SigningKey),
        };
        Assert.Contains(_factory.Logs.Entries, e => e.Message.Contains("rotated")); // the flow really logged something
        foreach (var secret in secrets)
            Assert.DoesNotContain(_factory.Logs.Entries, e =>
                e.Message.Contains(secret) || e.State.Values.Any(v => v?.ToString()?.Contains(secret) == true));
    }
}
