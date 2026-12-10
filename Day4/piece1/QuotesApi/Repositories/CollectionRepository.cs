using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Repositories;

public class CollectionRepository : ICollectionRepository
{
    private readonly QuotesDbContext _db;

    public CollectionRepository(QuotesDbContext db)
    {
        _db = db;
    }

    public async Task<Collection?> GetByIdAsync(int id, CancellationToken ct)
    {
        return await _db.Collections
            .FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    public async Task AddAsync(Collection collection, CancellationToken ct)
    {
        _db.Collections.Add(collection);
        await _db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(Collection collection, CancellationToken ct)
    {
        await _db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Collection collection, CancellationToken ct)
    {
        _db.Collections.Remove(collection);
        await _db.SaveChangesAsync(ct);
    }
}
