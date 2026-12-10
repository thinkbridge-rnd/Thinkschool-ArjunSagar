using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace Quotes.Tests.Integration;

/// <summary>
/// Every integration test class joins this collection, so xUnit creates ONE <see cref="DatabaseFixture"/> per test run:
/// it starts the SQL Server container before the first test and disposes it after the last (Testcontainers' Ryuk
/// reaper removes it as a backup if the process dies). Tests stay isolated because each test's
/// <see cref="QuotesApiFactory"/> creates and drops its own database on that shared server.
/// Provider comes from TEST_DB_PROVIDER: unset/"Sqlite" (fast local default, no container) or "SqlServer".
/// </summary>
[CollectionDefinition(Name)]
public sealed class IntegrationCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "Integration";
}

public sealed class DatabaseFixture : IAsyncLifetime
{
    private MsSqlContainer? _container;

    public static string Provider { get; } = ReadProvider();

    public static bool UsesSqlServer => Provider == "SqlServer";

    /// <summary>The running fixture (set by xUnit before the first test, cleared after the last).</summary>
    public static DatabaseFixture? Current { get; private set; }

    private static string ReadProvider()
    {
        var value = Environment.GetEnvironmentVariable("TEST_DB_PROVIDER");
        if (string.IsNullOrWhiteSpace(value)) return "Sqlite";
        return value is "Sqlite" or "SqlServer"
            ? value
            : throw new InvalidOperationException($"TEST_DB_PROVIDER must be 'Sqlite' or 'SqlServer', not '{value}'.");
    }

    public async Task InitializeAsync()
    {
        Current = this;
        if (!UsesSqlServer) return;

        // No fallback: if the container cannot start, StartAsync throws and every test fails.
        _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        Current = null;
        if (_container is not null) await _container.DisposeAsync();
    }

    /// <summary>Creates an empty, uniquely named database on the shared server and returns its connection string.</summary>
    public string CreateDatabase(out string name)
    {
        var container = _container ?? throw new InvalidOperationException("SQL Server container is not running.");
        name = $"it_{Guid.NewGuid():N}";
        Execute(container.GetConnectionString(), $"CREATE DATABASE [{name}]");
        return new SqlConnectionStringBuilder(container.GetConnectionString()) { InitialCatalog = name }.ConnectionString;
    }

    public void DropDatabase(string name)
    {
        var container = _container;
        if (container is null) return;
        SqlConnection.ClearAllPools(); // pooled connections would block the drop
        Execute(container.GetConnectionString(),
            $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END");
    }

    private static void Execute(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
