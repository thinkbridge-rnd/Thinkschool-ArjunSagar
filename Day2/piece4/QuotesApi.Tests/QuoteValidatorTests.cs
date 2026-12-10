using QuotesApi.Extensions;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public class QuoteValidatorTests
{
    [Fact]
    public void Validate_MissingFields_ReturnsBothErrors()
    {
        var (quote, errors) = new QuoteValidator().Validate(new CreateQuoteRequest(" ", null));
        Assert.Null(quote);
        Assert.Contains("author", errors.Keys);
        Assert.Contains("text", errors.Keys);
    }

    [Fact]
    public void Validate_ValidRequest_ReturnsQuoteAndNoErrors()
    {
        var (quote, errors) = new QuoteValidator().Validate(new CreateQuoteRequest("A", "B"));
        Assert.NotNull(quote);
        Assert.Empty(errors);
    }
}
