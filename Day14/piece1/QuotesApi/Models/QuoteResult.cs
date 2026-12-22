namespace QuotesApi.Models;

public sealed record QuoteError(string Field, string Message);

public sealed record QuoteResult(Quote? Quote, IReadOnlyList<QuoteError> Errors)
{
    public bool IsSuccess => Quote is not null;
}
