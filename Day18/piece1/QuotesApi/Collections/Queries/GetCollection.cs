using MediatR;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Collections.Queries;

public sealed record GetCollectionQuery(int Id) : IRequest<CollectionView?>;

/// <summary>
/// Read path of GET /api/collections/{id}: one no-tracking projection, no aggregate. Each item is left-joined to its
/// quote (the soft-delete filter applies to that side), so the integrity check needs no second query.
/// </summary>
public sealed class GetCollectionHandler : IRequestHandler<GetCollectionQuery, CollectionView?>
{
    private readonly QuotesDbContext _db;
    private readonly ILogger<Collection> _logger;

    public GetCollectionHandler(QuotesDbContext db, ILogger<Collection> logger)
    {
        _db = db;
        _logger = logger;
    }

    internal sealed record Row(int Id, string Name, List<ItemRow> Items);

    internal sealed record ItemRow(int QuoteId, DateTime AddedAt, bool QuoteExists);

    internal static IQueryable<Row> Build(QuotesDbContext db, int id) =>
        db.Collections
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new Row(
                c.Id,
                c.Name,
                (from i in c.Items
                 join q in db.Quotes on i.QuoteId equals q.Id into quotes
                 from q in quotes.DefaultIfEmpty()
                 orderby i.QuoteId
                 select new ItemRow(i.QuoteId, i.AddedAt, q != null)).ToList()));

    public async Task<CollectionView?> Handle(GetCollectionQuery query, CancellationToken ct)
    {
        var row = await Build(_db, query.Id).FirstOrDefaultAsync(ct);

        if (row is null)
            return null;

        // Integrity check: report items whose quote no longer exists (missing or soft-deleted). The response is unchanged; only a warning is logged.
        var missing = row.Items.Count(i => !i.QuoteExists);

        if (missing > 0)
            _logger.LogWarning(
                "Collection {CollectionId} has {MissingCount} items whose quote no longer exists",
                query.Id, missing);

        return new CollectionView(
            row.Id,
            row.Name,
            row.Items.Select(i => new CollectionItemView(i.QuoteId, i.AddedAt)).ToList());
    }
}
