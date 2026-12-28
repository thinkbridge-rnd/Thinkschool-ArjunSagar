using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

/// <summary>
/// Upgrade path of the latest migration (BoundAuthorAndIndex) on the active provider, using a disposable database:
/// migrate to the previous migration, insert rows, migrate to the latest, and check the rows survived and the model has no pending changes.
/// Fresh creation through the whole history is already covered by DatabaseSetupTests.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class MigrationUpgradeTests
{
    private const string Latest = "BoundAuthorAndIndex";

    [Fact]
    public async Task LatestMigration_PreservesExistingRows_AndLeavesNoPendingModelChanges()
    {
        string? sqlServerDb = null;
        string? sqliteFile = null;
        try
        {
            QuotesDbContext db;
            if (DatabaseFixture.UsesSqlServer)
            {
                var cs = DatabaseFixture.Current!.CreateDatabase(out sqlServerDb);
                db = new SqlServerQuotesDbContext(new DbContextOptionsBuilder<SqlServerQuotesDbContext>().UseSqlServer(cs).Options);
            }
            else
            {
                sqliteFile = Path.Combine(Path.GetTempPath(), $"upgrade_{Guid.NewGuid():N}.db");
                db = new QuotesDbContext(new DbContextOptionsBuilder<QuotesDbContext>().UseSqlite($"Data Source={sqliteFile}").Options);
            }

            await using (db)
            {
                var migrator = db.GetService<IMigrator>();
                var all = db.Database.GetMigrations().ToList();
                var latest = all.Single(m => m.EndsWith(Latest, StringComparison.Ordinal));
                var previous = all[all.IndexOf(latest) - 1];

                await migrator.MigrateAsync(previous);
                Assert.DoesNotContain(latest, await db.Database.GetAppliedMigrationsAsync());

                var longAuthor = new string('A', 200); // the new upper bound
                await db.Database.ExecuteSqlRawAsync(
                    "INSERT INTO Quotes (Author, Text, IsDeleted) VALUES ({0}, {1}, 0), ({2}, {3}, 0), ({4}, {5}, 1)",
                    "Ada Lovelace", "Kept text one", longAuthor, "Kept text two (boundary author)", "Deleted Author", "Soft-deleted text");

                await migrator.MigrateAsync(latest);

                Assert.Equal(all, await db.Database.GetAppliedMigrationsAsync());
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
                Assert.False(db.Database.HasPendingModelChanges());

                await db.Database.OpenConnectionAsync();
                var rows = new List<(string Author, string Text, bool Deleted)>();
                await using (var cmd = db.Database.GetDbConnection().CreateCommand())
                {
                    cmd.CommandText = "SELECT Author, Text, IsDeleted FROM Quotes ORDER BY Id";
                    await using var reader = await cmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync()) rows.Add((reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)));
                }
                Assert.Equal(
                    new[]
                    {
                        ("Ada Lovelace", "Kept text one", false),
                        (longAuthor, "Kept text two (boundary author)", false),
                        ("Deleted Author", "Soft-deleted text", true),
                    },
                    rows);

                // Index names present on Quotes after the upgrade: SQL Server has the narrow and the covering index, SQLite only the narrow one
                // (it has no INCLUDE, so a second Author index there would be a duplicate).
                await using var indexCmd = db.Database.GetDbConnection().CreateCommand();
                indexCmd.CommandText = db.Database.IsSqlServer()
                    ? "SELECT name FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Quotes') AND name LIKE 'IX_Quotes_Author%' ORDER BY name"
                    : "SELECT name FROM sqlite_master WHERE type = 'index' AND name LIKE 'IX_Quotes_Author%' ORDER BY name";
                var indexes = new List<string>();
                await using (var indexReader = await indexCmd.ExecuteReaderAsync())
                    while (await indexReader.ReadAsync()) indexes.Add(indexReader.GetString(0));
                Assert.Equal(
                    db.Database.IsSqlServer() ? new[] { "IX_Quotes_Author", "IX_Quotes_Author_Covering" } : new[] { "IX_Quotes_Author" },
                    indexes);
            }
        }
        finally
        {
            if (sqlServerDb is not null) DatabaseFixture.Current?.DropDatabase(sqlServerDb);
            if (sqliteFile is not null)
            {
                SqliteConnection.ClearAllPools();
                SqlConnection.ClearAllPools();
                File.Delete(sqliteFile);
            }
        }
    }
}
