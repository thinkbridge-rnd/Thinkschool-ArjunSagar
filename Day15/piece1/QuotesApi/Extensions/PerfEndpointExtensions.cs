using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Extensions;

/// <summary>
/// Day 11 profiling mode ("Perf:Profiling", off by default and set nowhere in the repository's configuration files).
/// When on, the app exposes only /health and two read-only, optimized profiling endpoints that return the same response:
/// GET /api/perf/authors-with-quotes (EF Core) and GET /api/perf/authors-with-quotes/dapper (Dapper, Day 12). It refuses to
/// start unless it is wired to the local QuotesPerformanceTask2 database. Migrations and development-user seeding are skipped (see Program.cs).
/// </summary>
public static partial class PerfEndpointExtensions
{
    private const string RequiredDatabase = "QuotesPerformanceTask2";   // the isolated copy; the Task 1 database QuotesPerformance is deliberately rejected
    private const int RequiredPort = 1434;
    private static readonly string[] LoopbackHosts = ["127.0.0.1", "localhost", "[::1]"];

    /// <summary>Runs before anything else is registered, so a mis-wired run stops before it can reach any database or Azure.</summary>
    public static void RequireLocalProfilingSetup(IConfiguration configuration)
    {
        if (configuration["Database:Provider"] != "SqlServer")
            throw new InvalidOperationException("Profiling mode requires Database:Provider=SqlServer.");
        if (configuration.GetValue<bool>("Azure:Enabled"))
            throw new InvalidOperationException("Profiling mode requires Azure:Enabled=false.");
        if (configuration.GetValue<bool>("OpenTelemetry:ExportEnabled"))
            throw new InvalidOperationException("Profiling mode requires OpenTelemetry:ExportEnabled=false.");

        // Messages name the rule only: the connection string contains the password and is never echoed.
        var raw = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrEmpty(raw))
            throw new InvalidOperationException("Profiling mode requires a connection string.");
        var cs = new SqlConnectionStringBuilder(raw);
        var parts = cs.DataSource.Replace("tcp:", "", StringComparison.OrdinalIgnoreCase).Split(',');
        if (parts.Length != 2 || !LoopbackHosts.Contains(parts[0], StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Profiling mode requires the SQL Server host to be 127.0.0.1 or localhost, with an explicit port.");
        if (!int.TryParse(parts[1], out var port) || port != RequiredPort)
            throw new InvalidOperationException($"Profiling mode requires SQL Server port {RequiredPort}.");
        if (!string.Equals(cs.InitialCatalog, RequiredDatabase, StringComparison.Ordinal))
            throw new InvalidOperationException($"Profiling mode requires the database to be exactly '{RequiredDatabase}'.");
        if (cs.IntegratedSecurity || cs.Authentication != SqlAuthenticationMethod.NotSpecified || !string.IsNullOrEmpty(cs.AttachDBFilename))
            throw new InvalidOperationException("Profiling mode requires plain SQL authentication.");

        // The listening address must be set explicitly and be loopback only.
        var urls = configuration["urls"];
        if (string.IsNullOrEmpty(urls) || urls.Split(';').Any(u => !LoopbackHosts.Contains(new Uri(u.Replace("*", "x")).Host, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Profiling mode requires --urls with loopback addresses only.");
    }

    /// <summary>Second layer: even on a loopback listener, reject any request whose peer is not a loopback address.</summary>
    public static WebApplication UseLoopbackOnly(this WebApplication app)
    {
        app.Use((context, next) => context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip)
            ? next(context)
            : Task.FromResult(context.Response.StatusCode = StatusCodes.Status403Forbidden));
        return app;
    }

    public static WebApplication MapPerfEndpoints(this WebApplication app)
    {
        app.MapGet("/api/perf/authors-with-quotes", GetAuthorsWithQuotesAsync);
        app.MapDapperPerfEndpoint();
        return app;
    }

    // Day 11 Task 2: the N+1 of Task 1 replaced by ONE statement. The selected authors are a subquery that is joined to their quotes,
    // so the database picks the authors and returns their quotes in a single round trip. Each row carries the author-list value
    // ("Group"), which is the grouping key: SQL Server decides (with its collation) which quotes belong to which listed author, exactly
    // as the per-author equality did before, and .NET only has to cut the ordered rows into groups.
    private static async Task<IResult> GetAuthorsWithQuotesAsync(QuotesDbContext db, CancellationToken ct, int take = 50)
    {
        if (take is < 1 or > 100)
            return Results.BadRequest("take must be between 1 and 100.");

        var authors = db.Quotes.AsNoTracking()
            .Select(q => q.Author).Distinct().OrderBy(a => a).Take(take);

        // Projection: only the three fields of the response, so a narrow covering index can serve the query.
        var rows = await (from a in authors
                          join q in db.Quotes.AsNoTracking() on a equals q.Author
                          orderby a, q.Id
                          select new { Group = a, q.Id, q.Author, q.Text })
            .ToListAsync(ct);

        var result = new List<AuthorWithQuotes>();
        foreach (var group in rows.GroupBy(r => r.Group))
        {
            var quotes = group.Select(r => new QuoteView(r.Id, r.Author, r.Text)).ToList();
            result.Add(new AuthorWithQuotes(group.Key, quotes.Count, quotes));
        }
        return Results.Ok(result);
    }

    private sealed record QuoteView(int Id, string Author, string Text);
    private sealed record AuthorWithQuotes(string Author, int QuoteCount, List<QuoteView> Quotes);
}
