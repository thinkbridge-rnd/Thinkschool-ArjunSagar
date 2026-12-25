using QuotesApi.Extensions;
using QuotesApi.Models;

namespace QuotesApi.Services;

public interface IQuoteValidator
{
    /// <summary>
    /// Builds a quote from the request. Returns the quote on success or
    /// ready-to-use validation errors on failure.
    /// </summary>
    (Quote? Quote, Dictionary<string, string[]> Errors) Validate(CreateQuoteRequest request, QuoteOwner owner);
}
