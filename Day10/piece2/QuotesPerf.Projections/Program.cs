using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesPerf;

// Read-only demonstration. The local-only guard runs first. EnsureAsync is never called (no create, migrate or seed);
// ValidateAsync only reads. Nothing here calls SaveChanges.
try
{
    var target = LocalTarget.FromEnvironment();
    Console.WriteLine($"target: {target.Display} (local-only guard passed)");
    await PerfDatabase.ValidateAsync(target);

    // Log only the executed commands (SQL text and parameters). Parameter VALUES are shown only with sensitive data logging,
    // which is switched on only when DOTNET_ENVIRONMENT is explicitly "Development"; the value used here is a fixed demonstration author.
    var sql = new List<string>();
    var development = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") == "Development";
    var builder = new DbContextOptionsBuilder<SqlServerQuotesDbContext>(PerfDatabase.Options(target))
        .LogTo(sql.Add, [RelationalEventId.CommandExecuted], LogLevel.Information, DbContextLoggerOptions.None);
    if (development) builder.EnableSensitiveDataLogging();
    var options = builder.Options;

    var author = "Author 010";   // a local variable (not a const), so EF Core sends it as a parameter; exists in the deterministic dataset
    Console.WriteLine($"sensitive data logging: {(development ? "on (development)" : "off")}; demonstration author: {author}");

    // ---------------------------------------------------------------- 1. whole entities
    Console.WriteLine();
    Console.WriteLine("== 1. Original query: whole Quote entities ==");
    Console.WriteLine("db.Quotes.AsNoTracking().Where(q => q.Author == author).OrderBy(q => q.Id).ToList()");
    List<Quote> entities;
    using (var db = new SqlServerQuotesDbContext(options))
        entities = db.Quotes.AsNoTracking().Where(q => q.Author == author).OrderBy(q => q.Id).ToList();
    PrintSql(sql);
    Console.WriteLine($"rows returned: {entities.Count}");
    if (entities.Count == 0) throw new InvalidOperationException("The demonstration author has no quotes.");

    // ---------------------------------------------------------------- 2. projection
    Console.WriteLine();
    Console.WriteLine("== 2. Projected query: Select into QuoteSummaryDto (Id, Author) ==");
    Console.WriteLine("db.Quotes.AsNoTracking().Where(q => q.Author == author).OrderBy(q => q.Id).Select(q => new QuoteSummaryDto { Id = q.Id, Author = q.Author }).ToList()");
    List<QuoteSummaryDto> dtos;
    using (var db = new SqlServerQuotesDbContext(options))
        dtos = db.Quotes.AsNoTracking().Where(q => q.Author == author).OrderBy(q => q.Id)
            .Select(q => new QuoteSummaryDto { Id = q.Id, Author = q.Author }).ToList();
    PrintSql(sql);
    Console.WriteLine($"rows returned: {dtos.Count}");

    Console.WriteLine();
    Console.WriteLine("== 3. What the two statements select ==");
    Console.WriteLine("Compare the two SELECT lists above. Both WHERE clauses also contain [q].[IsDeleted] = CAST(0 AS bit): that is the global query filter, a predicate and not a selected column.");
    Require(dtos.Select(d => (d.Id, d.Author)).SequenceEqual(entities.Select(e => (e.Id, e.Author))), "projected Id/Author values differ from the entities");
    Console.WriteLine($"projected Id and Author values match the entities for all {dtos.Count} rows: True");

    // ---------------------------------------------------------------- 4. client-side evaluation
    Console.WriteLine();
    Console.WriteLine("== 4. Accidental client-side evaluation: ToList() before Where() ==");
    Console.WriteLine("db.Quotes.AsNoTracking().OrderBy(q => q.Id).ToList().Where(q => q.Author == author).ToList()");
    List<Quote> clientFiltered; int fetchedByBadQuery;
    using (var db = new SqlServerQuotesDbContext(options))
    {
        var everything = db.Quotes.AsNoTracking().OrderBy(q => q.Id).ToList();   // the database returns every active quote here
        fetchedByBadQuery = everything.Count;
        clientFiltered = everything.Where(q => q.Author == author).ToList();     // ...and this Where runs in .NET (LINQ to Objects)
    }
    PrintSql(sql);
    Console.WriteLine($"entities fetched from the database: {fetchedByBadQuery}; kept after filtering in .NET: {clientFiltered.Count}");

    Console.WriteLine();
    Console.WriteLine("== 5. Fix: Where() before ToList() ==");
    Console.WriteLine("db.Quotes.AsNoTracking().Where(q => q.Author == author).OrderBy(q => q.Id).ToList()");
    List<Quote> serverFiltered;
    using (var db = new SqlServerQuotesDbContext(options))
        serverFiltered = db.Quotes.AsNoTracking().Where(q => q.Author == author).OrderBy(q => q.Id).ToList();
    PrintSql(sql);
    Console.WriteLine($"entities fetched from the database: {serverFiltered.Count}");

    Console.WriteLine();
    Console.WriteLine("== 6. Comparison ==");
    Require(clientFiltered.Select(q => q.Id).SequenceEqual(serverFiltered.Select(q => q.Id)), "bad and fixed queries returned different quotes");
    Console.WriteLine($"matching quotes: client-side filter {clientFiltered.Count}, server-side filter {serverFiltered.Count}, identical Ids in identical order: True");
    Console.WriteLine($"entities fetched from the database: bad {fetchedByBadQuery} vs fixed {serverFiltered.Count}");

    Console.WriteLine();
    Console.WriteLine("dataset re-validated after the demonstrations:");
    await PerfDatabase.ValidateAsync(target);
    Console.WriteLine("RESULT: OK");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"RESULT: FAILED ({ex.GetType().Name}): {ex.Message}");
    return 1;
}

// Prints the command(s) EF Core logged since the last call, exactly as logged, and returns the text.
static void PrintSql(List<string> captured)
{
    var text = string.Join(Environment.NewLine, captured);
    captured.Clear();
    Console.WriteLine("-- SQL as logged by EF Core:");
    Console.WriteLine(text);
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

public sealed record QuoteSummaryDto
{
    public int Id { get; init; }
    public string Author { get; init; } = "";
}
