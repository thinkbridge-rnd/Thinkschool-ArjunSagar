using Microsoft.Extensions.Options;
using QuotesApi.Caching;
using QuotesApi.Data;

namespace QuotesApi.BackgroundJobs;

public interface IQuoteImporter
{
    Task ImportAsync(QuoteImportJob job, CancellationToken ct);
}

/// <summary>Scoped: the worker resolves it from a new scope per job, so every job has its own DbContext.</summary>
public sealed class QuoteImporter(QuotesDbContext db, IOptions<QuoteImportOptions> options, QuoteListCache listCache) : IQuoteImporter
{
    public async Task ImportAsync(QuoteImportJob job, CancellationToken ct)
    {
        if (options.Value.SimulatedWorkMs > 0)
            await Task.Delay(options.Value.SimulatedWorkMs, ct);

        db.Quotes.AddRange(job.Quotes);

        // One SaveChanges is one transaction on a relational provider: the whole batch is stored, or none of it.
        await db.SaveChangesAsync(ct);
        await listCache.InvalidateAsync();
    }
}
