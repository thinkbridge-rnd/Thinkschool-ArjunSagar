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

    public async Task<Collection?> GetById(int id)
    {
        return await _db.Collections
            .FirstOrDefaultAsync(c => c.Id == id);
    }

    public async Task Add(Collection collection)
    {
        _db.Collections.Add(collection);
        await _db.SaveChangesAsync();
    }

    public async Task Update(Collection collection)
    {
        await _db.SaveChangesAsync();
    }

    public async Task Delete(Collection collection)
    {
        _db.Collections.Remove(collection);
        await _db.SaveChangesAsync();
    }
}