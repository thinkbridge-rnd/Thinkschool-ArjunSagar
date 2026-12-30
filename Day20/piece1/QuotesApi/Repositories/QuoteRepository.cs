using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Outbox;
using QuotesApi.Services;

namespace QuotesApi.Repositories;

public class QuoteRepository : IQuoteRepository
{
    private readonly QuotesDbContext _db;
    private readonly IClock _clock;

    public QuoteRepository(QuotesDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task<List<Quote>> GetAllAsync(
        int page, int size, CancellationToken ct)
    {
        return await _db.Quotes
            .AsNoTracking()
            .OrderBy(q => q.Id)
            .Skip((page - 1) * size)
            .Take(size)
            .ToListAsync(ct);
    }

    public async Task<Quote?> GetByIdAsync(
        int id, CancellationToken ct)
    {
        return await _db.Quotes
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == id, ct);
    }

    public async Task<HashSet<int>> GetExistingIdsAsync(
        IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        var found = await _db.Quotes
            .AsNoTracking()
            .Where(q => ids.Contains(q.Id))
            .Select(q => q.Id)
            .ToListAsync(ct);

        return found.ToHashSet();
    }

    public async Task<Quote> CreateAsync(
        Quote quote, CancellationToken ct)
    {
        // One transaction for the quote and its event: both are committed or neither is. An exception before the commit
        // disposes the transaction, which rolls it back.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        _db.Quotes.Add(quote);
        await _db.SaveChangesAsync(ct); // the database generates quote.Id, which the event needs

        _db.OutboxMessages.Add(OutboxMessage.ForQuote(quote, _clock.UtcNow));
        await _db.SaveChangesAsync(ct);

        await transaction.CommitAsync(ct);
        return quote;
    }

    public async Task<bool> DeleteAsync(
        int id, CancellationToken ct)
    {
        var quote = await _db.Quotes
            .FirstOrDefaultAsync(q => q.Id == id, ct);

        if (quote is null)
            return false;

        quote.Delete();
        await _db.SaveChangesAsync(ct);

        return true;
    }
}