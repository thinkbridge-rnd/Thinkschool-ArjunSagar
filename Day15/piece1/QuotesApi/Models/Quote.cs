using System.Text.Json.Serialization;

namespace QuotesApi.Models;

public class Quote
{
    public const int MaxAuthorLength = 200;
    public const int MaxTextLength = 1000;

    public int Id { get; private set; }
    public string Author { get; private set; } = null!;
    public string Text { get; private set; } = null!;

    [JsonIgnore]
    public bool IsDeleted { get; private set; }

    // Creator identity (validated issuer + subject). Immutable after creation, never serialized,
    // and null for quotes that predate ownership: nobody owns those.
    [JsonIgnore]
    public string? CreatedByIssuer { get; private set; }

    [JsonIgnore]
    public string? CreatedBySubject { get; private set; }

    private Quote() { }

    public static QuoteResult Create(string? author, string? text, QuoteOwner owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var errors = new List<QuoteError>();

        var trimmedAuthor = author?.Trim();
        var trimmedText = text?.Trim();

        if (string.IsNullOrEmpty(trimmedAuthor))
            errors.Add(new("author", "Author is required."));
        else if (trimmedAuthor.Length > MaxAuthorLength)
            errors.Add(new("author", $"Author must be at most {MaxAuthorLength} characters."));

        if (string.IsNullOrEmpty(trimmedText))
            errors.Add(new("text", "Text is required."));
        else if (trimmedText.Length > MaxTextLength)
            errors.Add(new("text", $"Text must be at most {MaxTextLength} characters."));

        return errors.Count > 0
            ? new QuoteResult(null, errors)
            : new QuoteResult(
                new Quote
                {
                    Author = trimmedAuthor!,
                    Text = trimmedText!,
                    CreatedByIssuer = owner.Issuer,
                    CreatedBySubject = owner.Subject
                },
                errors);
    }

    public void Delete() => IsDeleted = true;

    /// <summary>True only when both issuer and subject match exactly. Legacy (ownerless) quotes never match.</summary>
    public bool IsOwnedBy(QuoteOwner? caller) =>
        caller is not null &&
        CreatedByIssuer is not null &&
        CreatedBySubject is not null &&
        string.Equals(CreatedByIssuer, caller.Issuer, StringComparison.Ordinal) &&
        string.Equals(CreatedBySubject, caller.Subject, StringComparison.Ordinal);
}
