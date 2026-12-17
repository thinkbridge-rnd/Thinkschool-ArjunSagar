using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesPerf;

/// <summary>Identity resolution, tracked versus untracked states and modifications. Each fact is computed, then checked against what EF Core documents.</summary>
public static class TrackingDemo
{
    public static void Run(DbContextOptions<SqlServerQuotesDbContext> options)
    {
        Console.WriteLine();
        Console.WriteLine("== Identity resolution ==");

        // Two SEPARATE queries for the same row, in one context.
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var a = db.Quotes.AsTracking().Single(q => q.Id == 1);
            var b = db.Quotes.AsTracking().Single(q => q.Id == 1);
            Show("A  tracked, two separate queries", ReferenceEquals(a, b), true, db.ChangeTracker.Entries().Count(), 1);
        }
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var a = db.Quotes.AsNoTracking().Single(q => q.Id == 1);
            var b = db.Quotes.AsNoTracking().Single(q => q.Id == 1);
            Show("B  AsNoTracking, two separate queries", ReferenceEquals(a, b), false, db.ChangeTracker.Entries().Count(), 0);
        }
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var a = db.Quotes.AsNoTrackingWithIdentityResolution().Single(q => q.Id == 1);
            var b = db.Quotes.AsNoTrackingWithIdentityResolution().Single(q => q.Id == 1);
            Show("C  AsNoTrackingWithIdentityResolution, two separate queries", ReferenceEquals(a, b), false, db.ChangeTracker.Entries().Count(), 0);
            Console.WriteLine("     (identity resolution works inside ONE query execution, not across separate queries)");
        }

        // ONE query whose result contains the same row twice: Where(Id == 1) UNION ALL Where(Id == 1).
        Console.WriteLine("D  one query returning the same row twice (UNION ALL):");
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var r = db.Quotes.Where(q => q.Id == 1).Concat(db.Quotes.Where(q => q.Id == 1)).AsTracking().ToList();
            Show("   tracked", ReferenceEquals(r[0], r[1]), true, db.ChangeTracker.Entries().Count(), 1, r.Count);
        }
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var r = db.Quotes.Where(q => q.Id == 1).Concat(db.Quotes.Where(q => q.Id == 1)).AsNoTracking().ToList();
            Show("   AsNoTracking", ReferenceEquals(r[0], r[1]), false, db.ChangeTracker.Entries().Count(), 0, r.Count);
        }
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var r = db.Quotes.Where(q => q.Id == 1).Concat(db.Quotes.Where(q => q.Id == 1)).AsNoTrackingWithIdentityResolution().ToList();
            Show("   AsNoTrackingWithIdentityResolution", ReferenceEquals(r[0], r[1]), true, db.ChangeTracker.Entries().Count(), 0, r.Count);
        }

        Console.WriteLine();
        Console.WriteLine("== Entity states and modification (SaveChanges is never called) ==");
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var q = db.Quotes.AsTracking().Single(x => x.Id == 1);
            var entry = db.Entry(q);
            Console.WriteLine($"E1 tracked, after load:       state={entry.State}");
            Check(entry.State == EntityState.Unchanged, "tracked entity should be Unchanged after load");

            q.Delete();   // the only public mutator; sets IsDeleted = true in memory
            db.ChangeTracker.DetectChanges();
            var p = entry.Property(nameof(Quote.IsDeleted));
            Console.WriteLine($"E2 tracked, after Delete():   state={entry.State} IsDeleted original={p.OriginalValue} current={p.CurrentValue} isModified={p.IsModified} hasChanges={db.ChangeTracker.HasChanges()}");
            Check(entry.State == EntityState.Modified && p.IsModified && db.ChangeTracker.HasChanges(), "tracked entity should be Modified");
        }
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var q = db.Quotes.AsNoTracking().Single(x => x.Id == 1);
            var entry = db.Entry(q);
            Console.WriteLine($"E3 untracked, after load:     state={entry.State} entries={db.ChangeTracker.Entries().Count()}");
            Check(entry.State == EntityState.Detached, "untracked entity should be Detached");

            q.Delete();
            db.ChangeTracker.DetectChanges();
            Console.WriteLine($"E4 untracked, after Delete(): state={db.Entry(q).State} IsDeleted(in memory)={q.IsDeleted} hasChanges={db.ChangeTracker.HasChanges()} entries={db.ChangeTracker.Entries().Count()}");
            Check(db.Entry(q).State == EntityState.Detached && !db.ChangeTracker.HasChanges(), "untracked change must not be seen by the change tracker");
        }
        using (var db = new SqlServerQuotesDbContext(options))
        {
            var active = db.Quotes.Count();
            var deleted = db.Quotes.IgnoreQueryFilters().Count(x => x.IsDeleted);
            Console.WriteLine($"E5 fresh context reads database: active={active} softDeleted={deleted} (unchanged)");
            Check(active == PerfDatabase.RowCount && deleted == 0, "the database must be unchanged");
        }
    }

    private static void Show(string label, bool sameInstance, bool expectedSame, int entries, int expectedEntries, int? rows = null)
    {
        var rowText = rows is null ? "" : $" rows={rows}";
        Console.WriteLine($"{label,-60} sameInstance={sameInstance}{rowText} entries={entries}");
        Check(sameInstance == expectedSame && entries == expectedEntries, $"unexpected result for: {label.Trim()}");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException($"Demonstration check failed: {message}");
    }
}
