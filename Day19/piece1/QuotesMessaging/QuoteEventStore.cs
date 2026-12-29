using Microsoft.Data.Sqlite;

namespace QuotesMessaging;

public enum ProcessResult { Applied, Duplicate }

public sealed class InvalidQuoteEventException(string message) : Exception(message);

/// <summary>
/// The consumers' database: the deduplication records and the business data live together, so one transaction covers
/// both. Every competing worker process must use the same file.
/// </summary>
public sealed class QuoteEventStore
{
    private const int SqliteBusy = 5;
    private const int MaxBusyAttempts = 15;

    private readonly string _connectionString;

    public QuoteEventStore(string path)
    {
        // SQLite waits up to 1 s for another writer. Short, because that wait blocks and cannot be cancelled;
        // RetryWhenBusyAsync repeats it and checks for cancellation in between.
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, DefaultTimeout = 1 }.ConnectionString;
    }

    public Task InitializeAsync(CancellationToken ct) => RetryWhenBusyAsync(() =>
    {
        using var db = Open();
        return Execute(db, null, """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS ProcessedMessages (
                Subscription   TEXT NOT NULL,
                MessageId      TEXT NOT NULL,
                ProcessedBy    TEXT NOT NULL,
                ProcessedAtUtc TEXT NOT NULL,
                PRIMARY KEY (Subscription, MessageId));
            CREATE TABLE IF NOT EXISTS AuthorStats (Author TEXT PRIMARY KEY, QuoteCount INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS QuoteAudit (Id INTEGER PRIMARY KEY, QuoteId INTEGER NOT NULL, Author TEXT NOT NULL);
            """);
    }, ct);

    /// <summary>
    /// Applies the subscription's business change once per (subscription, messageId). When this returns, the result is
    /// committed. When it throws, nothing was saved and the message can safely be delivered again.
    /// </summary>
    public Task<ProcessResult> ProcessAsync(
        string subscription, string messageId, string worker, QuotePublished e, CancellationToken ct) =>
        RetryWhenBusyAsync(() =>
        {
            using var db = Open();

            // BEGIN IMMEDIATE: takes SQLite's single write lock now, so two workers holding the same MessageId run one
            // after the other. The second one then sees the first one's committed record.
            using var tx = db.BeginTransaction(deferred: false);

            var inserted = Execute(db, tx, """
                INSERT INTO ProcessedMessages (Subscription, MessageId, ProcessedBy, ProcessedAtUtc)
                VALUES ($subscription, $messageId, $worker, $now)
                ON CONFLICT (Subscription, MessageId) DO NOTHING
                """,
                ("$subscription", subscription), ("$messageId", messageId),
                ("$worker", worker), ("$now", DateTime.UtcNow.ToString("O")));

            if (inserted == 0)
                return ProcessResult.Duplicate; // disposing the transaction rolls it back; there is nothing to save

            ApplyBusinessChange(db, tx, subscription, e); // if this throws, the record above is rolled back too

            tx.Commit();
            return ProcessResult.Applied;
        }, ct);

    private static void ApplyBusinessChange(SqliteConnection db, SqliteTransaction tx, string subscription, QuotePublished e)
    {
        if (e.QuoteId <= 0 || string.IsNullOrWhiteSpace(e.Author) || string.IsNullOrWhiteSpace(e.Text))
            throw new InvalidQuoteEventException("QuoteId, Author and Text are required.");

        switch (subscription)
        {
            case Topology.AuthorStats: // not idempotent by itself: running it twice would count the quote twice
                Execute(db, tx, """
                    INSERT INTO AuthorStats (Author, QuoteCount) VALUES ($author, 1)
                    ON CONFLICT (Author) DO UPDATE SET QuoteCount = QuoteCount + 1
                    """, ("$author", e.Author));
                break;
            case Topology.QuoteAudit:
                Execute(db, tx, "INSERT INTO QuoteAudit (QuoteId, Author) VALUES ($quoteId, $author)",
                    ("$quoteId", e.QuoteId), ("$author", e.Author));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(subscription), subscription, "Unknown subscription.");
        }
    }

    /// <summary>Rows of a read-only query, for the demo report and the tests.</summary>
    public IReadOnlyList<string> Query(string sql)
    {
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
            rows.Add(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(reader.GetValue)));
        return rows;
    }

    /// <summary>
    /// Brief contention is not a message failure, so it must not use up one of the message's few deliveries.
    /// Repeating is safe because a busy attempt has saved nothing. The attempts are limited; after that it is a failure.
    /// </summary>
    private static async Task<T> RetryWhenBusyAsync<T>(Func<T> action, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested(); // never after a commit: committed work must be reported as committed
            try
            {
                return action();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteBusy && attempt < MaxBusyAttempts)
            {
                await Task.Delay(Random.Shared.Next(20, 100), ct);
            }
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }

    private static int Execute(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return command.ExecuteNonQuery();
    }
}
