using QuotesApi.Extensions;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public class QuoteValidatorTests
{
    [Fact]
    public void Validate_MissingFields_ReturnsBothErrors()
    {
        var errors = new QuoteValidator().Validate(new CreateQuoteRequest(" ", null));
        Assert.Contains("author", errors.Keys);
        Assert.Contains("text", errors.Keys);
    }

    [Fact]
    public void Validate_ValidRequest_ReturnsNoErrors()
    {
        Assert.Empty(new QuoteValidator().Validate(new CreateQuoteRequest("A", "B")));
    }
}
