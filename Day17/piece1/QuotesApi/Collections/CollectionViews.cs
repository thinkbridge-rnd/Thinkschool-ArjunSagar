namespace QuotesApi.Collections;

// Read models. They are shaped for the screen that uses them and are never the aggregate.

/// <summary>
/// GET /api/collections/{id}. Serializes to exactly the shape the API has always returned
/// (id, name, items[quoteId, addedAt]); ownership is not part of it.
/// </summary>
public sealed record CollectionView(int Id, string Name, IReadOnlyList<CollectionItemView> Items);

public sealed record CollectionItemView(int QuoteId, DateTime AddedAt);

/// <summary>
/// GET /api/collections/{id}/details. Denormalized for a collection details screen: each item carries its quote's
/// author and text. An item whose quote is missing or soft-deleted is kept, with IsAvailable false and
/// Author/Text null, so the content of a deleted quote is never exposed.
/// </summary>
public sealed record CollectionDetailsView(int Id, string Name, int ItemCount, IReadOnlyList<CollectionDetailsItemView> Items);

public sealed record CollectionDetailsItemView(int QuoteId, DateTime AddedAt, string? Author, string? Text, bool IsAvailable);
