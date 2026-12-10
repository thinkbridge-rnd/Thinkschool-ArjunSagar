using QuotesApi.Extensions;

namespace QuotesApi.Services;

public sealed class QuoteValidator : IQuoteValidator
{
    public Dictionary<string, string[]> Validate(CreateQuoteRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Author))
            errors["author"] = new[] { "Author is required." };

        if (string.IsNullOrWhiteSpace(request.Text))
            errors["text"] = new[] { "Text is required." };

        return errors;
    }
}
