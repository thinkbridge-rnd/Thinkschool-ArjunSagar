using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;

namespace QuotesPerf;

/// <summary>
/// Tracked versus untracked read of all 10,000 rows. Both variants run the same ordered query; only the tracking mode differs.
/// The measured region is exactly the synchronous ToList(). Context creation, query composition, correctness checks,
/// ChangeTracker inspection, output and disposal are all outside it.
/// </summary>
public static class TrackingBenchmark
{
    private const int WarmUps = 3;
    private const int Rounds = 7;

    private sealed record Sample(double Ms, long Bytes, int Gen0, int Gen1, int Gen2);

    public static void Run(DbContextOptions<SqlServerQuotesDbContext> options)
    {
        // Reference Ids from an independent projection query, never used by the measured variants.
        List<int> reference;
        using (var db = new SqlServerQuotesDbContext(options))
            reference = db.Quotes.AsNoTracking().OrderBy(q => q.Id).Select(q => q.Id).ToList();
        if (reference.Count != PerfDatabase.RowCount)
            throw new InvalidOperationException($"Reference query returned {reference.Count} rows.");

        Console.WriteLine();
        Console.WriteLine("== Benchmark: 10,000-row read, tracked vs untracked ==");
        Console.WriteLine("tracked:   db.Quotes.AsTracking().OrderBy(q => q.Id).ToList()");
        Console.WriteLine("untracked: db.Quotes.AsNoTracking().OrderBy(q => q.Id).ToList()");
        Console.WriteLine($"runtime={Environment.Version} gc={(System.Runtime.GCSettings.IsServerGC ? "server" : "workstation")} concurrentGC=default warm-ups={WarmUps}/variant measured={Rounds}/variant");

        for (var i = 0; i < WarmUps; i++)
        {
            Measure(true, options, reference, "tracked");
            Measure(false, options, reference, "untracked");
        }
        Console.WriteLine("warm-up complete (results discarded, correctness still checked)");

        var tracked = new List<Sample>();
        var untracked = new List<Sample>();
        for (var round = 1; round <= Rounds; round++)
        {
            // Alternating order: tracked first on odd rounds, untracked first on even rounds.
            var trackedFirst = round % 2 == 1;
            var first = trackedFirst ? ("tracked", true) : ("untracked", false);
            var second = trackedFirst ? ("untracked", false) : ("tracked", true);
            foreach (var (name, isTracked) in new[] { first, second })
            {
                var order = name == first.Item1 ? 1 : 2;
                var run = Measure(isTracked, options, reference, name);
                (isTracked ? tracked : untracked).Add(run);
                Console.WriteLine($"round {round} position {order}: {name,-9} time={run.Ms,9:F3} ms  allocated={run.Bytes,12:N0} bytes  gc0/1/2={run.Gen0}/{run.Gen1}/{run.Gen2}");
            }
        }

        Console.WriteLine();
        var tMs = Median(tracked.Select(r => r.Ms)); var uMs = Median(untracked.Select(r => r.Ms));
        var tB = Median(tracked.Select(r => (double)r.Bytes)); var uB = Median(untracked.Select(r => (double)r.Bytes));
        Console.WriteLine($"median tracked:   time={tMs:F3} ms  allocated={tB:N0} bytes");
        Console.WriteLine($"median untracked: time={uMs:F3} ms  allocated={uB:N0} bytes");
        Console.WriteLine($"time:       untracked is {tMs / uMs:F2}x faster ({(tMs - uMs) / tMs * 100:F1}% less time)");
        Console.WriteLine($"allocation: untracked allocates {tB / uB:F2}x less ({(tB - uB) / tB * 100:F1}% fewer bytes, {tB - uB:N0} bytes saved)");
        Console.WriteLine("allocation = GC.GetTotalAllocatedBytes(precise: true) delta, process-wide: includes new managed allocations by EF Core and SqlClient on any thread;");
        Console.WriteLine("  excludes unmanaged memory and anything allocated before the region; reuse of already pooled buffers is not a new allocation.");
    }

    private static Sample Measure(bool tracked, DbContextOptions<SqlServerQuotesDbContext> options, List<int> reference, string variant)
    {
        using var db = new SqlServerQuotesDbContext(options);                                   // fresh context, built before measuring
        IQueryable<QuotesApi.Models.Quote> query = tracked
            ? db.Quotes.AsTracking().OrderBy(q => q.Id)
            : db.Quotes.AsNoTracking().OrderBy(q => q.Id);                                      // composed before measuring

        var gen0 = GC.CollectionCount(0); var gen1 = GC.CollectionCount(1); var gen2 = GC.CollectionCount(2);
        var bytes0 = GC.GetTotalAllocatedBytes(precise: true);
        var t0 = Stopwatch.GetTimestamp();

        var rows = query.ToList();                                                              // ---- measured region ----

        var t1 = Stopwatch.GetTimestamp();
        var bytes1 = GC.GetTotalAllocatedBytes(precise: true);
        var g0 = GC.CollectionCount(0) - gen0; var g1 = GC.CollectionCount(1) - gen1; var g2 = GC.CollectionCount(2) - gen2;

        // Correctness, outside the measured region.
        if (rows.Count != PerfDatabase.RowCount)
            throw new InvalidOperationException($"{variant}: returned {rows.Count} rows, expected {PerfDatabase.RowCount}.");
        if (!rows.Select(r => r.Id).SequenceEqual(reference))
            throw new InvalidOperationException($"{variant}: Ids differ from the reference list or are in a different order.");
        var tracking = db.ChangeTracker.Entries().Count();
        if (tracking != (tracked ? PerfDatabase.RowCount : 0))
            throw new InvalidOperationException($"{variant}: ChangeTracker holds {tracking} entities.");

        return new Sample(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds, bytes1 - bytes0, g0, g1, g2);
    }

    private static double Median(IEnumerable<double> values)
    {
        var s = values.Order().ToList();
        return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }
}
