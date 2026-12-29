using Microsoft.Data.Sqlite;

namespace QuotesMessaging.Tests;

public sealed class QuoteEventStoreTests : IDisposable
{
    private readonly TempStore _db = new();

    public void Dispose() => _db.Dispose();

    private static QuotePublished Quote(int id) => new(id, "Ada", "Text");

    private static Task<ProcessResult> Process(QuoteEventStore store, QuotePublished e, string subscription = Topology.AuthorStats) =>
        store.ProcessAsync(subscription, e.MessageId, "test", e, CancellationToken.None);

    [Fact]
    public async Task SameMessageId_IsAppliedOncePerSubscription()
    {
        Assert.Equal(ProcessResult.Applied, await Process(_db.Store, Quote(1)));
        Assert.Equal(ProcessResult.Duplicate, await Process(_db.Open(), Quote(1))); // a restarted worker still knows it
        Assert.Equal(ProcessResult.Applied, await Process(_db.Store, Quote(1), Topology.QuoteAudit));

        Assert.Equal("1", _db.AuthorTotal);
        Assert.Equal("1", _db.AuditRows);
    }

    [Fact]
    public async Task ConcurrentDuplicates_AndDistinctMessages_GiveExactCounts()
    {
        const int workers = 8, messages = 25;
        using var ready = new Barrier(workers);

        // Every worker handles every message, all starting together on their own connections.
        var results = await Task.WhenAll(Enumerable.Range(0, workers).Select(_ => Task.Factory.StartNew(() =>
        {
            var store = _db.Open();
            ready.SignalAndWait();
            return Enumerable.Range(1, messages).Select(id => Process(store, Quote(id)).GetAwaiter().GetResult()).ToList();
        }, TaskCreationOptions.LongRunning)));

        Assert.Equal(messages, results.SelectMany(r => r).Count(r => r == ProcessResult.Applied));
        Assert.Equal($"{messages}", _db.AuthorTotal);
    }

    [Fact]
    public async Task WriteLockHeldLongerThanTheSqliteTimeout_IsWaitedOut()
    {
        using var other = new SqliteConnection($"Data Source={_db.Path}");
        other.Open();
        var held = other.BeginTransaction(deferred: false);

        var processing = Task.Run(() => Process(_db.Store, Quote(1)));
        await Task.Delay(2500); // SQLite's own wait is 1 s, so at least one attempt has ended as busy
        Assert.False(processing.IsCompleted);
        held.Rollback();

        Assert.Equal(ProcessResult.Applied, await processing.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("1", _db.AuthorTotal);
    }

    [Fact]
    public async Task FailedBusinessChange_AlsoRollsBackTheDeduplicationRecord()
    {
        await Assert.ThrowsAsync<InvalidQuoteEventException>(() => Process(_db.Store, Quote(1) with { Author = "" }));
        Assert.Equal("0", _db.ProcessedRows);

        // So a later attempt with the same id is not mistaken for a duplicate.
        Assert.Equal(ProcessResult.Applied, await Process(_db.Store, Quote(1)));
    }
}
