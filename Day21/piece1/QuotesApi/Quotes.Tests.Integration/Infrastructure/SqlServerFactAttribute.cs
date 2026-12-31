namespace Quotes.Tests.Integration;

/// <summary>
/// A test that needs the disposable Testcontainers SQL Server (T-SQL only). When the run uses SQLite it is reported as
/// skipped, the test class is never constructed and nothing tries to connect to SQL Server.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (!DatabaseFixture.UsesSqlServer)
            Skip = "Requires the SQL Server provider (TEST_DB_PROVIDER=SqlServer).";
    }
}

/// <summary>The Theory counterpart of <see cref="SqlServerFactAttribute"/>.</summary>
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        if (!DatabaseFixture.UsesSqlServer)
            Skip = "Requires the SQL Server provider (TEST_DB_PROVIDER=SqlServer).";
    }
}
