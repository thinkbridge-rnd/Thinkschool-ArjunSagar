using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QuotesApi.Caching;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

/// <summary>The real endpoints, HybridCache and database. Redis is a fake, except in the test where it is unreachable.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class QuoteListCacheTests : IDisposable
{
    private const string Url = "/api/quotes?page=1&size=10";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly ListQueries _queries = new();
    private readonly QuotesApiFactory _factory;

    public QuoteListCacheTests()
    {
        // A file database: the shared query has its own connection, as in production.
        _factory = new QuotesApiFactory(useFileDatabase: true, configureServices: s =>
        {
            s.ConfigureDbContext<QuotesDbContext>(o => o.AddInterceptors(_queries));
            s.ConfigureDbContext<SqlServerQuotesDbContext>(o => o.AddInterceptors(_queries));
        });
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ConcurrentMisses_ForOneKey_RunOneQuery()
    {
        using var api = CachedApi(new FakeRedis());
        await PostAsync(await LoginAsync(api), "Shared");
        var cache = api.Services.GetRequiredService<QuoteListCache>();
        var release = _queries.HoldNext();

        // Each call has joined the pending load by the time it returns its task, and the query cannot finish before the release.
        var callers = Enumerable.Range(0, 50).Select(_ => cache.GetAsync(1, 10, CancellationToken.None)).ToArray();
        await _queries.Held.WaitAsync(Timeout);
        Assert.DoesNotContain(callers, c => c.IsCompleted);
        release();

        var pages = await Task.WhenAll(callers).WaitAsync(Timeout);
        Assert.All(pages, page => Assert.Equal("Shared", Assert.Single(page).Text));
        Assert.Equal(1, _queries.Count);
    }

    [Fact]
    public async Task FirstCallerCancelling_DoesNotFailTheCallersThatJoinedIt()
    {
        using var api = CachedApi(new FakeRedis());
        await PostAsync(await LoginAsync(api), "Shared");
        var cache = api.Services.GetRequiredService<QuoteListCache>();
        using var disconnect = new CancellationTokenSource();
        var release = _queries.HoldNext();

        var first = cache.GetAsync(1, 10, disconnect.Token);
        var second = cache.GetAsync(1, 10, CancellationToken.None);
        await _queries.Held.WaitAsync(Timeout);
        await disconnect.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        release();

        Assert.Equal("Shared", Assert.Single(await second.WaitAsync(Timeout)).Text);
        Assert.Equal(1, _queries.Count);
    }

    [Fact]
    public async Task CreateDeleteAndImport_EachRefreshTheCachedList()
    {
        using var api = CachedApi(new FakeRedis());
        var http = await LoginAsync(api);
        Assert.Empty(await CachedTextsAsync(http));

        var id = await PostAsync(http, "Created");
        Assert.Equal(["Created"], await CachedTextsAsync(http));

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/quotes/{id}")).StatusCode);
        Assert.Empty(await CachedTextsAsync(http));

        var import = await http.PostAsJsonAsync("/api/quotes/import", new { quotes = new[] { new { author = "Ada", text = "Imported" } } });
        Assert.Equal(HttpStatusCode.Accepted, import.StatusCode);
        // The worker saves and invalidates in the background. Far below the 15 s expiry, so only invalidation can explain a new list.
        var deadline = DateTime.UtcNow.AddSeconds(8);
        string[] texts;
        while ((texts = await TextsAsync(http)).Length == 0 && DateTime.UtcNow < deadline)
            await Task.Delay(50);
        Assert.Equal(["Imported"], texts);
    }

    [Fact]
    public async Task RestartedInstance_ReadsTheListFromRedis_WithTheSameJsonAsWithoutCache()
    {
        var redis = new FakeRedis();
        using var before = CachedApi(redis);
        await PostAsync(await LoginAsync(before), "Kept \"in\" Redis é");
        var uncached = await _factory.CreateClient().GetStringAsync(Url); // this host has the cache off
        Assert.Equal(uncached, await before.CreateClient().GetStringAsync(Url));

        _queries.Reset();
        using var after = CachedApi(redis); // empty memory, same Redis
        Assert.Equal(uncached, await after.CreateClient().GetStringAsync(Url));

        Assert.Equal(0, _queries.Count);
    }

    [Fact]
    public async Task RedisUnreachable_ReadsAndWritesStillWork()
    {
        using var api = CachedApi(redis: null); // the real client, and nothing listens on port 1
        var http = await LoginAsync(api);
        Assert.Empty(await TextsAsync(http));

        await PostAsync(http, "Saved without Redis");

        Assert.Equal(["Saved without Redis"], await TextsAsync(http));
        Assert.Contains(_factory.Logs.Entries, l => l.Message.StartsWith("Quote list invalidation did not reach Redis"));
    }

    [Fact]
    public void EnabledWithoutARedisConnection_StopsStartup()
    {
        using var api = _factory.WithWebHostBuilder(b => b.UseSetting("Cache:Enabled", "true"));

        Assert.Contains("ConnectionStrings:Redis", Assert.Throws<InvalidOperationException>(() => api.CreateClient()).Message);
    }

    [Fact]
    public async Task ByDefault_TheCacheIsOff_AndEveryRequestReadsTheDatabase()
    {
        await TextsAsync(_factory.CreateClient());
        await TextsAsync(_factory.CreateClient());

        Assert.False(_factory.Services.GetRequiredService<QuoteListCache>().Enabled);
        Assert.Equal(2, _queries.Count);
    }

    private WebApplicationFactory<Program> CachedApi(FakeRedis? redis) => _factory.WithWebHostBuilder(b =>
    {
        b.UseSetting("Cache:Enabled", "true");
        b.UseSetting("ConnectionStrings:Redis", "127.0.0.1:1");
        if (redis is not null)
            b.ConfigureServices(s =>
            {
                s.RemoveAll<IDistributedCache>();
                s.AddSingleton<IDistributedCache>(redis);
            });
    });

    private static Task<HttpClient> LoginAsync(WebApplicationFactory<Program> api) => api.CreateClient().LoginAsync(api.Services);

    private static async Task<int> PostAsync(HttpClient http, string text)
    {
        var res = await http.PostAsJsonAsync("/api/quotes", new { author = "Ada", text });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task<string[]> TextsAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<JsonElement>(Url)).EnumerateArray().Select(q => q.GetProperty("text").GetString()!).ToArray();

    /// <summary>Reads the list twice and proves that the second read came from the cache.</summary>
    private async Task<string[]> CachedTextsAsync(HttpClient http)
    {
        var texts = await TextsAsync(http);
        _queries.Reset();
        Assert.Equal(texts, await TextsAsync(http));
        Assert.Equal(0, _queries.Count);
        return texts;
    }

    /// <summary>A subclass on purpose: HybridCache ignores MemoryDistributedCache itself, because it is not a real second level.</summary>
    private sealed class FakeRedis() : MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

    /// <summary>Counts the paged list query only, and can hold one until the test releases it.</summary>
    private sealed class ListQueries : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource? _release;
        private int _count;

        public int Count => Volatile.Read(ref _count);
        public Task Held => _held.Task;
        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public Action HoldNext()
        {
            var release = _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return () => release.TrySetResult();
        }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            if (command.CommandText.Contains("OFFSET"))
            {
                Interlocked.Increment(ref _count);
                if (Interlocked.Exchange(ref _release, null) is { } release)
                {
                    _held.TrySetResult();
                    await release.Task.WaitAsync(ct);
                }
            }

            return result;
        }
    }
}
