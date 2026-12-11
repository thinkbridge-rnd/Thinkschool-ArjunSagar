using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public class QuoteRepository : IQuoteRepository
{
    private readonly QuotesDbContext _db;

    public QuoteRepository(QuotesDbContext db)
    {
        _db = db;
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
        _db.Quotes.Add(quote);
        await _db.SaveChangesAsync(ct);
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