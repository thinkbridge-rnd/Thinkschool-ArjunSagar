using MediatR;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Collections.Queries;

public sealed record GetCollectionDetailsQuery(int Id) : IRequest<CollectionDetailsView?>;

/// <summary>
/// Read path of GET /api/collections/{id}/details: a single no-tracking projection that left-joins each item to its
/// quote. The soft-delete query filter applies to the joined quotes, so a deleted quote yields a null join row:
/// IsAvailable is false and no author or text is selected. Collections hold at most 50 items.
/// </summary>
public sealed class GetCollectionDetailsHandler : IRequestHandler<GetCollectionDetailsQuery, CollectionDetailsView?>
{
    private readonly QuotesDbContext _db;
    private readonly ILogger<Collection> _logger;

    public GetCollectionDetailsHandler(QuotesDbContext db, ILogger<Collection> logger)
    {
        _db = db;
        _logger = logger;
    }

    internal static IQueryable<CollectionDetailsView> Build(QuotesDbContext db, int id) =>
        db.Collections
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CollectionDetailsView(
                c.Id,
                c.Name,
                c.Items.Count,
                (from i in c.Items
                 join q in db.Quotes on i.QuoteId equals q.Id into quotes
                 from q in quotes.DefaultIfEmpty()
                 orderby i.QuoteId
                 select new CollectionDetailsItemView(
                     i.QuoteId,
                     i.AddedAt,
                     q == null ? null : q.Author,
                     q == null ? null : q.Text,
                     q != null)).ToList()));

    public async Task<CollectionDetailsView?> Handle(GetCollectionDetailsQuery query, CancellationToken ct)
    {
        var view = await Build(_db, query.Id).FirstOrDefaultAsync(ct);

        if (view is null)
            return null;

        // Same integrity warning as GET /api/collections/{id}, from the bounded list already read.
        var missing = view.Items.Count(i => !i.IsAvailable);

        if (missing > 0)
            _logger.LogWarning(
                "Collection {CollectionId} has {MissingCount} items whose quote no longer exists",
                query.Id, missing);

        return view;
    }
}
