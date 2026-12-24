using System.Text.Json.Serialization;

namespace QuotesApi.Models;

public class Collection
{
    public int Id { get; private set; }
    public string Name { get; private set; } = null!;

    // Legacy client-supplied owner. Kept only so existing rows are preserved; it carries no
    // authority, is never serialized, and new collections always store 0 here.
    [JsonIgnore]
    public int OwnerId { get; private set; }

    // Creator identity (validated issuer + subject). Immutable after creation, never serialized,
    // and null for collections that predate ownership: nobody owns those.
    [JsonIgnore]
    public string? CreatedByIssuer { get; private set; }

    [JsonIgnore]
    public string? CreatedBySubject { get; private set; }

    private readonly List<CollectionItem> _items = new();

    public IReadOnlyList<CollectionItem> Items
        => _items.AsReadOnly();

    private Collection() { }

    public Collection(string name, QuoteOwner owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        if (string.IsNullOrWhiteSpace(name) ||
            name.Trim().Length < 3 ||
            name.Trim().Length > 80)
        {
            throw new ArgumentException(
                "Collection name must be 3-80 characters.");
        }

        Name = name.Trim();
        CreatedByIssuer = owner.Issuer;
        CreatedBySubject = owner.Subject;
    }

    /// <summary>True only when both issuer and subject match exactly. Legacy (ownerless) collections never match.</summary>
    public bool IsOwnedBy(QuoteOwner? caller) =>
        caller is not null &&
        CreatedByIssuer is not null &&
        CreatedBySubject is not null &&
        string.Equals(CreatedByIssuer, caller.Issuer, StringComparison.Ordinal) &&
        string.Equals(CreatedBySubject, caller.Subject, StringComparison.Ordinal);

    public void AddItem(int quoteId, DateTime addedAt)
    {
        if (_items.Count >= 50)
            throw new InvalidOperationException(
                "Collection cannot contain more than 50 quotes.");

        if (_items.Any(x => x.QuoteId == quoteId))
            throw new InvalidOperationException(
                "Quote already exists in this collection.");

        _items.Add(new CollectionItem(
            quoteId, addedAt));
    }

    public void RemoveItem(int quoteId)
    {
        var item = _items.FirstOrDefault(
            x => x.QuoteId == quoteId);

        if (item == null)
            throw new InvalidOperationException(
                "Quote does not exist in this collection.");

        _items.Remove(item);
    }
}