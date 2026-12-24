using QuotesApi.Extensions;
using QuotesApi.Models;

namespace QuotesApi.Services;

// Thin adapter: all business rules live in Quote.Create.
public sealed class QuoteValidator : IQuoteValidator
{
    public (Quote? Quote, Dictionary<string, string[]> Errors) Validate(CreateQuoteRequest request, QuoteOwner owner)
    {
        var result = Quote.Create(request.Author, request.Text, owner);

        var errors = result.Errors
            .GroupBy(e => e.Field)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Message).ToArray());

        return (result.Quote, errors);
    }
}
