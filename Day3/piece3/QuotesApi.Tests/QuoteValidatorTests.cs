using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public class QuoteValidatorTests
{
    private static readonly QuoteOwner Owner = new("iss", "sub");

    [Fact]
    public void Validate_MissingFields_ReturnsBothErrors()
    {
        var (quote, errors) = new QuoteValidator().Validate(new CreateQuoteRequest(" ", null), Owner);
        Assert.Null(quote);
        Assert.Contains("author", errors.Keys);
        Assert.Contains("text", errors.Keys);
    }

    [Fact]
    public void Validate_ValidRequest_ReturnsQuoteAndNoErrors()
    {
        var (quote, errors) = new QuoteValidator().Validate(new CreateQuoteRequest("A", "B"), Owner);
        Assert.NotNull(quote);
        Assert.Empty(errors);
    }
}
