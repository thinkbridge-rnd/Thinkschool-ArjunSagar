using Microsoft.Data.Sqlite;

namespace QuotesMessaging.Tests;

/// <summary>A real SQLite file per test. Open() returns another store on the same file, as another worker process would have.</summary>
public sealed class TempStore : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("quotes-messaging-");

    public TempStore()
    {
        Store = Open();
        Store.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    public string Path => System.IO.Path.Combine(_directory.FullName, "test.db");
    public QuoteEventStore Store { get; }

    public QuoteEventStore Open() => new(Path);

    public string AuthorTotal => Store.Query("SELECT COALESCE(SUM(QuoteCount), 0) FROM AuthorStats").Single();
    public string AuditRows => Store.Query("SELECT COUNT(*) FROM QuoteAudit").Single();
    public string ProcessedRows => Store.Query("SELECT COUNT(*) FROM ProcessedMessages").Single();

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Delete(recursive: true);
    }
}
