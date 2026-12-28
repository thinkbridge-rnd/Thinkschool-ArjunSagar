using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

/// <summary>
/// Test-only EF Core interceptor. Once armed, the next SaveChanges signals that it
/// has started and then waits on the token EF received. It can only finish early if
/// the request's cancellation token really flowed endpoint -> repository -> EF Core.
/// </summary>
public sealed class BlockingSaveInterceptor : SaveChangesInterceptor, IDisposable
{
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _cancellationObserved = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _teardown = new();
    private volatile bool _armed;
    private int _savedCount;

    public Task Started => _started.Task;
    public Task CancellationObserved => _cancellationObserved.Task;
    public int SavedCount => Volatile.Read(ref _savedCount);

    public void Arm() => _armed = true;
    public void Disarm() => _armed = false;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (!_armed)
            return result;

        _started.TrySetResult();

        // _teardown is only a safety net so a request whose token was NOT forwarded
        // cannot stay blocked forever after the test ends.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _teardown.Token);
        try
        {
            await Task.Delay(Timeout.Infinite, linked.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _cancellationObserved.TrySetResult();
            throw;
        }

        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (_armed)
            Interlocked.Increment(ref _savedCount);
        return ValueTask.FromResult(result);
    }

    public void Dispose()
    {
        // Idempotent: WebApplicationFactory may invoke Dispose(bool) more than once.
        _teardown.Cancel();
    }
}

[Collection(IntegrationCollection.Name)]
public class CollectionCancellationTests
{
    // Hang guard only: the test normally finishes in milliseconds via signals.
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(15);

    public static TheoryData<string> WriteEndpoints => new() { "create", "add-item", "remove-item" };

    private static async Task<int> PostForIdAsync(HttpClient http, string url, object body)
    {
        var res = await http.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    [Theory]
    [MemberData(nameof(WriteEndpoints))]
    public async Task WriteEndpoint_WhenRequestCancelledMidSave_BackendObservesCancellation_AndNothingPersists(
        string endpoint)
    {
        // A fresh factory (own in-memory database) per case; the interceptor is released in the finally below.
        using var interceptor = new BlockingSaveInterceptor();
        using var factory = new QuotesApiFactory(configureServices: s =>
        {
            // The app registers QuotesDbContext (SQLite) or SqlServerQuotesDbContext (SQL Server); intercept whichever is live.
            s.ConfigureDbContext<QuotesDbContext>(o => o.AddInterceptors(interceptor));
            s.ConfigureDbContext<SqlServerQuotesDbContext>(o => o.AddInterceptors(interceptor));
        });
        var http = await factory.CreateClient().LoginAsync(factory.Services);

        // Setup runs with the interceptor disarmed.
        var quoteId = await PostForIdAsync(http, "/api/quotes", new { author = "A", text = "One" });
        int collectionId = 0;
        if (endpoint != "create")
            collectionId = await PostForIdAsync(http, "/api/collections", new { name = "Favourites" });
        if (endpoint == "remove-item")
            Assert.Equal(HttpStatusCode.OK,
                (await http.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId })).StatusCode);

        var expectedItems = endpoint == "remove-item" ? 1 : 0;
        var expectedCollections = endpoint == "create" ? 0 : 1;

        using var cts = new CancellationTokenSource();
        interceptor.Arm();

        var request = endpoint switch
        {
            "create" => new HttpRequestMessage(HttpMethod.Post, "/api/collections")
            { Content = JsonContent.Create(new { name = "New" }) },
            "add-item" => new HttpRequestMessage(HttpMethod.Post, $"/api/collections/{collectionId}/items")
            { Content = JsonContent.Create(new { quoteId }) },
            _ => new HttpRequestMessage(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{quoteId}"),
        };

        var send = http.SendAsync(request, cts.Token);

        try
        {
            // Wait until the repository's SaveChanges has demonstrably started in EF Core.
            var first = await Task.WhenAny(interceptor.Started, send, Task.Delay(Guard));
            Assert.True(first == interceptor.Started,
                "The request never reached EF Core's SaveChanges.");

            cts.Cancel();

            // Server side first: EF Core itself received a cancelled token (the guard only
            // prevents a hang). Awaiting the client first would deadlock if the token were
            // not forwarded, because the in-process server would stay blocked.
            var observed = await Task.WhenAny(interceptor.CancellationObserved, Task.Delay(Guard));
            Assert.True(observed == interceptor.CancellationObserved,
                "The backend never observed cancellation: the token was not forwarded to EF Core.");

            // Client side: the call is cancelled.
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => send);
        }
        finally
        {
            // Always unblock the in-flight request, even on failure or when the token
            // was not forwarded, so nothing hangs the test run.
            interceptor.Dispose();
        }

        // The operation did not complete.
        interceptor.Disarm();
        Assert.Equal(0, interceptor.SavedCount);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var collections = await db.Collections.AsNoTracking().ToListAsync();
        Assert.Equal(expectedCollections, collections.Count);
        Assert.Equal(expectedItems, collections.Sum(c => c.Items.Count));
    }
}
