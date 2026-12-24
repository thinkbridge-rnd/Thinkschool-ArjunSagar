using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;

namespace QuotesApi.Extensions;

public static partial class PerfEndpointExtensions
{
    // Day 12 Task 2: the same read as GET /api/perf/authors-with-quotes, written as hand-made SQL with Dapper so the two can be compared.
    // Mapped by MapPerfEndpoints only, so it exists in profiling mode only and sits behind the same startup guards and loopback check.

    /// <summary>
    /// The statement EF Core generates for the optimized endpoint (Day 11 final-query-plan.sql), character for character,
    /// except that the parameter is named @take instead of @p. Only the value of take is ever sent as a parameter.
    /// </summary>
    internal const string DapperSql = @"SELECT [q2].[Author] AS [Group], [q3].[Id], [q3].[Author], [q3].[Text]
FROM (
    SELECT TOP(@take) [q0].[Author]
    FROM (
        SELECT DISTINCT [q].[Author]
        FROM [Quotes] AS [q]
        WHERE [q].[IsDeleted] = CAST(0 AS bit)
    ) AS [q0]
    ORDER BY [q0].[Author]
) AS [q2]
INNER JOIN (
    SELECT [q1].[Id], [q1].[Author], [q1].[Text]
    FROM [Quotes] AS [q1]
    WHERE [q1].[IsDeleted] = CAST(0 AS bit)
) AS [q3] ON [q2].[Author] = [q3].[Author]
ORDER BY [q2].[Author], [q3].[Id]";

    private static void MapDapperPerfEndpoint(this WebApplication app)
    {
        // The connection string is read once, now, from the DbContext's own options: the very string EF Core uses, taken from the
        // configuration snapshot that RequireLocalProfilingSetup validated at startup. No configuration is read per request, so a later
        // configuration reload cannot point this endpoint at a different database. Creating the context opens no connection.
        string connectionString;
        using (var scope = app.Services.CreateScope())
            connectionString = scope.ServiceProvider.GetRequiredService<QuotesDbContext>().Database.GetConnectionString()
                ?? throw new InvalidOperationException("Profiling mode requires a connection string.");

        app.MapGet("/api/perf/authors-with-quotes/dapper",
            (CancellationToken ct, int take = 50) => GetAuthorsWithQuotesDapperAsync(connectionString, take, ct));
    }

    internal static async Task<IResult> GetAuthorsWithQuotesDapperAsync(string connectionString, int take, CancellationToken ct)
    {
        if (take is < 1 or > 100)
            return Results.BadRequest("take must be between 1 and 100.");

        // A connection owned by this request only (never EF's), from the same SqlClient pool as EF's; disposing it returns it to the pool.
        // Command timeout is left at the SqlClient default, which is also what EF uses (it sets none).
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(ct);

        var rows = await connection.QueryAsync<DapperRow>(
            new CommandDefinition(DapperSql, new { take }, cancellationToken: ct));

        var result = new List<AuthorWithQuotes>();
        foreach (var group in rows.GroupBy(r => r.Group))
        {
            var quotes = group.Select(r => new QuoteView(r.Id, r.Author, r.Text)).ToList();
            result.Add(new AuthorWithQuotes(group.Key, quotes.Count, quotes));
        }
        return Results.Ok(result);
    }

    private sealed class DapperRow
    {
        public string Group { get; set; } = null!;
        public int Id { get; set; }
        public string Author { get; set; } = null!;
        public string Text { get; set; } = null!;
    }
}
