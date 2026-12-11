using Microsoft.EntityFrameworkCore;

namespace QuotesApi.Data;

/// <summary>
/// The same model as <see cref="QuotesDbContext"/> (all configuration is inherited), used only with SQL Server.
/// EF migrations are provider-specific, so SQL Server's live in Migrations/SqlServer and are tied to this type;
/// the SQLite migrations stay tied to <see cref="QuotesDbContext"/> and are never applied to SQL Server.
/// No IDesignTimeDbContextFactory is used on purpose: EF would also pick it for the base context. Tooling for this
/// context runs through the app host with Database__Provider=SqlServer (see API-CHANGES.md).
/// </summary>
public class SqlServerQuotesDbContext : QuotesDbContext
{
    public SqlServerQuotesDbContext(DbContextOptions<SqlServerQuotesDbContext> options)
        : base(options)
    {
    }
}
