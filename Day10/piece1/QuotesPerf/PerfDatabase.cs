using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;

namespace QuotesPerf;

public sealed record DatasetSummary(int Total, int Active, int Authors, int MinPerAuthor, int MaxPerAuthor, int Mismatches);

/// <summary>
/// Creates, seeds and validates the QuotesPerformance database. Every method takes a <see cref="LocalTarget"/>, so the
/// local-only guard has always run first. Nothing here ever drops or alters an existing database.
/// </summary>
public static class PerfDatabase
{
    public const int RowCount = 10_000;
    private const string ExpectedMigration = "20261209131617_InitialSqlServer";

    /// <summary>
    /// The dataset, generated with integer-only arithmetic so it is identical on every run: Ids 1..10000;
    /// h is a permutation of 0..10006 (7919 and 10007 are prime), u spreads it over 400 slots, and the author index
    /// f(u) = u*(u+400)/800 gives a mild skew (head authors have roughly three times the quotes of tail authors).
    /// </summary>
    private const string ExpectedCte = """
        WITH Numbers AS (
            SELECT TOP (10000) CAST(ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS int) AS n
            FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b
        ),
        Keyed AS (
            SELECT n, (n * 7919) % 10007 AS h FROM Numbers
        ),
        Expected AS (
            SELECT n AS Id,
                   CAST(CONCAT(N'Author ', RIGHT(CONCAT(N'000', 1 + ((h % 400) * ((h % 400) + 400)) / 800), 3)) AS nvarchar(200)) AS Author,
                   CAST(CONCAT(N'Quote ', n, N': ', REPLICATE(N'Sample quote text. ', 6 + n % 8)) AS nvarchar(1000)) AS [Text]
            FROM Keyed
        )
        """;

    // The CTE must directly precede the INSERT, so IDENTITY_INSERT is switched on before it and off after it.
    private const string SeedSql = "SET IDENTITY_INSERT dbo.Quotes ON;\n" + ExpectedCte + """

        INSERT INTO dbo.Quotes (Id, Author, [Text], IsDeleted, CreatedByIssuer, CreatedBySubject)
        SELECT Id, Author, [Text], 0, NULL, NULL FROM Expected;
        SET IDENTITY_INSERT dbo.Quotes OFF;
        """;

    private const string ValidateSql = ExpectedCte + """

        SELECT
            (SELECT COUNT(*) FROM dbo.Quotes),
            (SELECT COUNT(*) FROM dbo.Quotes WHERE IsDeleted = 0),
            (SELECT COUNT(DISTINCT Author) FROM dbo.Quotes),
            (SELECT MIN(c) FROM (SELECT COUNT(*) AS c FROM dbo.Quotes GROUP BY Author) AS g),
            (SELECT MAX(c) FROM (SELECT COUNT(*) AS c FROM dbo.Quotes GROUP BY Author) AS g),
            (SELECT COUNT(*) FROM Expected AS e
             FULL JOIN dbo.Quotes AS q
               ON q.Id = e.Id
              AND q.Author COLLATE Latin1_General_BIN2 = e.Author COLLATE Latin1_General_BIN2
              AND q.[Text] COLLATE Latin1_General_BIN2 = e.[Text] COLLATE Latin1_General_BIN2
              AND q.IsDeleted = 0 AND q.CreatedByIssuer IS NULL AND q.CreatedBySubject IS NULL
             WHERE e.Id IS NULL OR q.Id IS NULL);
        """;

    public static DbContextOptions<SqlServerQuotesDbContext> Options(LocalTarget target) =>
        new DbContextOptionsBuilder<SqlServerQuotesDbContext>()
            .UseSqlServer(target.ConnectionString)
            .Options;

    /// <summary>Verifies connectivity and existence, creates the database only if it is certainly absent, then seeds and validates.</summary>
    public static async Task<DatasetSummary> EnsureAsync(LocalTarget target)
    {
        var exists = await DatabaseExistsAsync(target);
        Console.WriteLine($"database {target.Database}: {(exists ? "exists" : "does not exist; creating it by applying the existing SQL Server migration")}");

        await using (var db = new SqlServerQuotesDbContext(Options(target)))
        {
            if (!exists)
            {
                await db.Database.MigrateAsync();
                if (!await DatabaseExistsAsync(target))
                    throw new InvalidOperationException("The database was not found after migrating.");
            }

            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
            if (applied.Count != 1 || applied[0] != ExpectedMigration || pending.Count != 0)
                throw new InvalidOperationException(
                    $"Unexpected schema: applied [{string.Join(", ", applied)}], pending [{string.Join(", ", pending)}]. Expected exactly {ExpectedMigration}.");
            Console.WriteLine($"migrations: applied [{applied[0]}], pending [none]");
        }

        await using var connection = new SqlConnection(target.ConnectionString);
        await connection.OpenAsync();

        await using var countCommand = new SqlCommand("SELECT COUNT(*) FROM dbo.Quotes", connection);
        var existing = (int)(await countCommand.ExecuteScalarAsync())!;
        if (existing == 0)
        {
            await using var tx = (SqlTransaction)await connection.BeginTransactionAsync();
            await using var seedCommand = new SqlCommand(SeedSql, connection, tx) { CommandTimeout = 120 };
            await seedCommand.ExecuteNonQueryAsync();
            await tx.CommitAsync();
            Console.WriteLine($"seed: inserted {RowCount} quotes");
        }
        else
        {
            Console.WriteLine($"seed: skipped, table already has {existing} rows (validated below)");
        }

        return await ValidateAsync(target);
    }

    /// <summary>Compares the table with the generated dataset row by row (binary collation). Throws unless it is exactly the expected 10,000 rows.</summary>
    public static async Task<DatasetSummary> ValidateAsync(LocalTarget target)
    {
        await using var connection = new SqlConnection(target.ConnectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(ValidateSql, connection) { CommandTimeout = 120 };
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        var s = new DatasetSummary(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2),
            reader.IsDBNull(3) ? 0 : reader.GetInt32(3), reader.IsDBNull(4) ? 0 : reader.GetInt32(4), reader.GetInt32(5));

        Console.WriteLine($"dataset: total={s.Total} active={s.Active} authors={s.Authors} quotesPerAuthor={s.MinPerAuthor}..{s.MaxPerAuthor} mismatchesVsGenerator={s.Mismatches}");
        if (s.Total != RowCount || s.Active != RowCount || s.Mismatches != 0)
            throw new InvalidOperationException("The Quotes table is not exactly the expected deterministic 10,000-row dataset. Nothing was changed.");
        return s;
    }

    /// <summary>
    /// Existence is read from master on a verified connection. A failed connection, an unreadable catalog or a login that cannot
    /// see every database aborts, because a NULL DB_ID would then not prove the database is absent.
    /// </summary>
    private static async Task<bool> DatabaseExistsAsync(LocalTarget target)
    {
        await using var connection = new SqlConnection(target.MasterConnectionString);
        await connection.OpenAsync();   // any connection or login failure propagates and aborts the run

        await using var permissionCommand = new SqlCommand(
            "SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin') = 1 OR HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DATABASE') = 1 THEN 1 ELSE 0 END",
            connection);
        var canSeeAll = Convert.ToInt32(await permissionCommand.ExecuteScalarAsync());
        if (canSeeAll != 1)
            throw new InvalidOperationException("The login cannot see all databases, so database existence cannot be determined reliably.");

        await using var versionCommand = new SqlCommand("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(50))", connection);
        var version = (string?)await versionCommand.ExecuteScalarAsync();
        Console.WriteLine($"sql server: connected (product version {version})");

        await using var cmd = new SqlCommand("SELECT state_desc FROM sys.databases WHERE name = @name", connection);
        cmd.Parameters.AddWithValue("@name", LocalTarget.RequiredDatabase);
        var state = (string?)await cmd.ExecuteScalarAsync();
        if (state is null) return false;
        if (state != "ONLINE")
            throw new InvalidOperationException($"Database {LocalTarget.RequiredDatabase} exists but is {state}.");
        return true;
    }
}
