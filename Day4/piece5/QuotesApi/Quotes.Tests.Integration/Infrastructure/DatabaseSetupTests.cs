using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

/// <summary>
/// Proves the test host's database is the application's real, migrated schema and that every factory is isolated.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class DatabaseSetupTests
{
    [Fact]
    public async Task Startup_AppliesEveryEfMigration_WithoutEnsureCreated()
    {
        using var factory = new QuotesApiFactory();
        factory.CreateClient(); // starting the host runs the application's own migration step

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var all = db.Database.GetMigrations().ToList();
        Assert.NotEmpty(all);
        Assert.Equal(all, await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());

        // EnsureCreated never writes this history table, so the rows prove migrations (not a model snapshot) built the schema.
        await db.Database.OpenConnectionAsync(); // EF opens lazily; raw commands need an open connection
        var connection = db.Database.GetDbConnection();
        var history = new List<string>();
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync()) history.Add(reader.GetString(0));
        }
        Assert.Equal(all.Order(StringComparer.Ordinal), history);

        var tables = new List<string>();
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = db.Database.IsSqlServer()
                ? "SELECT name FROM sys.tables"
                : "SELECT name FROM sqlite_master WHERE type = 'table'";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync()) tables.Add(reader.GetString(0));
        }
        Assert.Contains("Quotes", tables);
        Assert.Contains("Collections", tables);
        Assert.Contains("Users", tables);
        Assert.Contains("RefreshTokens", tables);
    }

    [Fact]
    public async Task ActiveProvider_MatchesTheRequestedProvider_SoCiCannotSilentlyFallBackToSqlite()
    {
        using var factory = new QuotesApiFactory();
        factory.CreateClient();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        if (DatabaseFixture.UsesSqlServer)
        {
            Assert.Equal("Microsoft.EntityFrameworkCore.SqlServer", db.Database.ProviderName);
            Assert.IsType<SqlServerQuotesDbContext>(db); // the SQL Server migration set is the one in use
            await db.Database.OpenConnectionAsync();
            await using var cmd = db.Database.GetDbConnection().CreateCommand();
            cmd.CommandText = "SELECT @@VERSION";
            Assert.Contains("Microsoft SQL Server 2022", (string)(await cmd.ExecuteScalarAsync())!);
        }
        else
        {
            Assert.Equal("Microsoft.EntityFrameworkCore.Sqlite", db.Database.ProviderName);
            Assert.Equal("DataSource=:memory:", db.Database.GetDbConnection().ConnectionString); // never the development database
        }
    }

    [Fact]
    public async Task EachFactory_GetsItsOwnDatabase()
    {
        using var first = new QuotesApiFactory();
        using var second = new QuotesApiFactory();
        first.CreateClient();
        second.CreateClient();

        async Task<string> NameAsync(QuotesApiFactory f)
        {
            await using var scope = f.Services.CreateAsyncScope();
            return scope.ServiceProvider.GetRequiredService<QuotesDbContext>().Database.GetDbConnection().Database;
        }

        var (a, b) = (await NameAsync(first), await NameAsync(second));
        if (DatabaseFixture.UsesSqlServer)
        {
            Assert.NotEqual(a, b);
            Assert.StartsWith("it_", a);
            Assert.StartsWith("it_", b);
        }
        else
        {
            Assert.Equal("main", a); // private in-memory connection per factory (isolation proven by the data test below)
        }
    }

    [Fact]
    public async Task DataWrittenThroughOneFactory_IsNotVisibleThroughAnother()
    {
        using var first = new QuotesApiFactory();
        using var second = new QuotesApiFactory();

        var firstClient = await first.CreateClient().LoginAsync(first.Services);
        var created = await firstClient.PostAsJsonAsync("/api/quotes", new { author = "A", text = "Only in the first host" });
        Assert.Equal(System.Net.HttpStatusCode.Created, created.StatusCode);

        var seenByFirst = await first.CreateClient().GetFromJsonAsync<JsonElement>("/api/quotes");
        var seenBySecond = await second.CreateClient().GetFromJsonAsync<JsonElement>("/api/quotes");
        Assert.Equal(1, seenByFirst.GetArrayLength());
        Assert.Equal(0, seenBySecond.GetArrayLength());

        await using var scope = second.Services.CreateAsyncScope();
        var secondDb = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        Assert.Equal(0, await secondDb.Users.CountAsync()); // the user seeded in the first host does not exist here
    }

    [Fact]
    public void ClockAdvancedInOneFactory_DoesNotAffectAnother()
    {
        using var first = new QuotesApiFactory();
        using var second = new QuotesApiFactory();
        var secondBefore = second.Clock.UtcNow;

        first.Clock.UtcNow = first.Clock.UtcNow.AddDays(30);

        Assert.Equal(secondBefore, second.Clock.UtcNow);
        Assert.NotSame(first.Clock, second.Clock);
        Assert.True(first.Clock.UtcNow > second.Clock.UtcNow.AddDays(29)); // only the first moved
    }
}
