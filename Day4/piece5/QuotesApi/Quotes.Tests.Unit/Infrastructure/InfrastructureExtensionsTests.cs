using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Extensions;

namespace Quotes.Tests.Unit.Infrastructure;

/// <summary>
/// Database provider selection. These settings decide which database (and which provider-specific migration set)
/// the whole application talks to, so a wrong or silently defaulted value must be impossible.
/// </summary>
public class InfrastructureExtensionsTests
{
    private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";
    private const string SqlServerProvider = "Microsoft.EntityFrameworkCore.SqlServer";

    private static ServiceProvider Build(Dictionary<string, string?> settings)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return new ServiceCollection().AddInfrastructure(configuration).BuildServiceProvider();
    }

    [Theory]
    [InlineData(null)]       // unset: local development default
    [InlineData("Sqlite")]   // explicit
    public void AddInfrastructure_SqliteOrUnsetProvider_UsesSqlite(string? provider)
    {
        // Arrange
        using var services = Build(new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Data Source=:memory:",
            ["Database:Provider"] = provider,
        });
        using var scope = services.CreateScope();

        // Act
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Assert
        db.Database.ProviderName.Should().Be(SqliteProvider);
        db.Should().NotBeOfType<SqlServerQuotesDbContext>();
    }

    [Fact]
    public void AddInfrastructure_SqlServerProvider_ResolvesTheSqlServerContextEverywhere()
    {
        // Arrange: the endpoints and repositories ask for QuotesDbContext; with SQL Server they must receive the
        // SQL Server context (its own migration set), and the same instance as a direct request for it.
        using var services = Build(new()
        {
            ["ConnectionStrings:DefaultConnection"] = "Server=localhost;Database=Quotes;Trusted_Connection=True;",
            ["Database:Provider"] = "SqlServer",
        });
        using var scope = services.CreateScope();

        // Act
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Assert
        db.Should().BeOfType<SqlServerQuotesDbContext>();
        db.Database.ProviderName.Should().Be(SqlServerProvider);
        scope.ServiceProvider.GetRequiredService<SqlServerQuotesDbContext>().Should().BeSameAs(db);
    }

    [Theory]
    [InlineData("Postgres")]
    [InlineData("sqlserver")] // provider names are exact: a typo must not silently select a different database
    public void AddInfrastructure_UnsupportedProvider_FailsFastNamingTheValue(string provider)
    {
        // Arrange
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Data Source=:memory:",
            ["Database:Provider"] = provider,
        }).Build();

        // Act
        var act = () => new ServiceCollection().AddInfrastructure(configuration);

        // Assert
        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*'{provider}'*Sqlite*SqlServer*");
    }

    [Fact]
    public void AddInfrastructure_MissingConnectionString_FailsFast()
    {
        // Arrange
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite",
        }).Build();

        // Act
        var act = () => new ServiceCollection().AddInfrastructure(configuration);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*connection string is missing*");
    }
}
