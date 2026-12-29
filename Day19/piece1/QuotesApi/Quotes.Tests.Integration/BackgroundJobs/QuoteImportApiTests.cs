using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.BackgroundJobs;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

/// <summary>The real endpoint, queue, worker, importer and database. A gate only decides when each job may proceed.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class QuoteImportApiTests : IDisposable
{
    private const string Url = "/api/quotes/import";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly Gate _gate = new();
    private readonly QuotesApiFactory _factory;

    public QuoteImportApiTests()
    {
        // A file database: the worker and the requests use separate connections, as in production.
        _factory = new QuotesApiFactory(useFileDatabase: true, configureServices: s =>
        {
            s.RemoveAll<QuoteImportQueue>();
            s.AddSingleton(sp => new QuoteImportQueue(
                Microsoft.Extensions.Options.Options.Create(new QuoteImportOptions { QueueCapacity = 1 }),
                sp.GetRequiredService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>()));
            s.RemoveAll<IQuoteImporter>();
            s.AddScoped<QuoteImporter>();
            s.AddScoped<IQuoteImporter>(sp => new GatedImporter(sp.GetRequiredService<QuoteImporter>(), _gate));
        });
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Import_Returns202WhileTheJobIsStillRunning_ThenSavesTheBatchForTheCaller()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        var res = await http.PostAsJsonAsync(Url, new
        {
            quotes = new object[]
            {
                new { author = "  Ada  ", text = " First ", createdBySubject = "999" }, // an owner in the body is ignored
                new { author = "Ada", text = "Second" },
            }
        });

        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(Guid.Empty, body.GetProperty("jobId").GetGuid());
        Assert.Equal(2, body.GetProperty("quoteCount").GetInt32());

        await _gate.StartedAsync(); // running, and not allowed to finish yet
        Assert.Empty(await TextsAsync(http));

        _gate.Release();
        await _gate.FinishedAsync();
        Assert.Equal(new[] { "First", "Second" }, await TextsAsync(http));

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var userId = (await db.Users.SingleAsync()).Id.ToString();
        Assert.All(await db.Quotes.ToListAsync(), q =>
        {
            Assert.Equal("Ada", q.Author);
            Assert.Equal((TestAuth.Issuer, userId), (q.CreatedByIssuer, q.CreatedBySubject));
        });
    }

    [Fact]
    public async Task DatabaseFailure_SavesNothingFromThatBatch_AndTheNextJobSucceeds()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        await using (var scope = _factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<QuotesDbContext>().Database
                .ExecuteSqlRawAsync("CREATE UNIQUE INDEX test_unique_author ON Quotes (Author)");
        _gate.Release();
        _gate.Release();

        await http.PostAsJsonAsync(Url, Batch(("Same", "Rolled back"), ("Same", "Violates the index")));
        await _gate.FinishedAsync();
        await http.PostAsJsonAsync(Url, Batch(("Other", "Saved")));
        await _gate.FinishedAsync();

        Assert.Equal(new[] { "Saved" }, await TextsAsync(http));
    }

    [Fact]
    public async Task FullQueue_Returns503WithRetryAfter()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        await http.PostAsJsonAsync(Url, Batch(("A", "running")));
        await _gate.StartedAsync();
        Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsJsonAsync(Url, Batch(("A", "waiting")))).StatusCode);

        await AssertUnavailableAsync(await http.PostAsJsonAsync(Url, Batch(("A", "too many"))));
    }

    [Fact]
    public async Task ClosedQueue_Returns503WithRetryAfter()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        _factory.Services.GetRequiredService<QuoteImportQueue>().Close();

        await AssertUnavailableAsync(await http.PostAsJsonAsync(Url, Batch(("A", "late"))));
    }

    [Theory]
    [InlineData("""{}""", "quotes")]
    [InlineData("""{"quotes":[]}""", "quotes")]
    [InlineData("""{"quotes":[null]}""", "quotes[0].author")]
    [InlineData("""{"quotes":[{"author":"A","text":"fine"},{"author":"A","text":" "}]}""", "quotes[1].text")]
    public async Task InvalidBatch_Returns400_AndQueuesNothing(string json, string expectedKey)
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        var res = await http.PostAsync(Url, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        await AssertInvalidAsync(res, expectedKey);
    }

    [Fact]
    public async Task BatchOf100_IsAccepted_And101_Returns400()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var quotes = Enumerable.Range(1, 101).Select(i => ("A", $"Quote {i}")).ToArray();

        await AssertInvalidAsync(await http.PostAsJsonAsync(Url, Batch(quotes)), "quotes");
        Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsJsonAsync(Url, Batch(quotes[..100]))).StatusCode);
    }

    [Fact]
    public async Task WithoutToken_Returns401_AndWithoutWriteScope_Returns403()
    {
        var anonymous = await _factory.CreateClient().PostAsJsonAsync(Url, Batch(("A", "x")));
        var reader = await _factory.CreateClient().LoginAsync(_factory.Services, "reader@example.com", canEditQuotes: false);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsJsonAsync(Url, Batch(("A", "x")))).StatusCode);
        AssertNothingAccepted();
    }

    private static object Batch(params (string Author, string Text)[] quotes) =>
        new { quotes = quotes.Select(q => new { author = q.Author, text = q.Text }) };

    private static async Task<string?[]> TextsAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<JsonElement>("/api/quotes?page=1&size=100"))
            .EnumerateArray().Select(q => q.GetProperty("text").GetString()).ToArray();

    private static async Task AssertUnavailableAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(10), res.Headers.RetryAfter?.Delta);
        Assert.Equal(503, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32());
    }

    private async Task AssertInvalidAsync(HttpResponseMessage res, string expectedKey)
    {
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var errors = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty(expectedKey, out _), errors.ToString());
        AssertNothingAccepted();
    }

    private void AssertNothingAccepted() =>
        Assert.DoesNotContain(_factory.Logs.Entries, l => l.Message.StartsWith("Import job", StringComparison.Ordinal));

    private sealed class Gate
    {
        private readonly Channel<bool> _started = Channel.CreateUnbounded<bool>();
        private readonly Channel<bool> _finished = Channel.CreateUnbounded<bool>();
        private readonly SemaphoreSlim _permits = new(0);

        public void Release() => _permits.Release();
        public Task StartedAsync() => _started.Reader.ReadAsync().AsTask().WaitAsync(Timeout);
        public Task FinishedAsync() => _finished.Reader.ReadAsync().AsTask().WaitAsync(Timeout);

        public async Task RunAsync(Func<Task> import, CancellationToken ct)
        {
            _started.Writer.TryWrite(true);
            await _permits.WaitAsync(ct);
            try { await import(); }
            finally { _finished.Writer.TryWrite(true); }
        }
    }

    private sealed class GatedImporter(QuoteImporter real, Gate gate) : IQuoteImporter
    {
        public Task ImportAsync(QuoteImportJob job, CancellationToken ct) => gate.RunAsync(() => real.ImportAsync(job, ct), ct);
    }
}
