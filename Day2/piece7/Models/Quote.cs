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

    private Quote() { }

    public static QuoteResult Create(string? author, string? text)
    {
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
                new Quote { Author = trimmedAuthor!, Text = trimmedText! },
                errors);
    }

    public void Delete() => IsDeleted = true;
}
