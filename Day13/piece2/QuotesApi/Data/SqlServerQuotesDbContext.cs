using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;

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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // SQL Server only (SQLite has no INCLUDE, so a second Author index there would be a pure duplicate of IX_Quotes_Author).
        // Covering index for the author-with-quotes read: the quotes of each listed author are read from it in (Author, Id) order,
        // without touching the clustered index. IX_Quotes_Author stays for the narrow DISTINCT author list.
        modelBuilder.Entity<Quote>()
            .HasIndex(q => q.Author, "IX_Quotes_Author_Covering")   // named: a second, separate index, not a reconfiguration of IX_Quotes_Author
            .HasDatabaseName("IX_Quotes_Author_Covering")
            .IncludeProperties(q => new { q.Text, q.IsDeleted });
    }
}
