using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class QuoteValidatorTests
{
    [Fact]
    public void Validate_ValidRequest_ReturnsQuoteAndNoErrors()
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest("Ada", "Hello");

        // Act
        var (quote, errors) = validator.Validate(request, new QuoteOwner("iss", "sub"));

        // Assert
        quote.Should().NotBeNull();
        quote!.Author.Should().Be("Ada");
        quote.Text.Should().Be("Hello");
        errors.Should().BeEmpty();
    }

    [Fact]
    public void Validate_ValidRequest_PassesTheOwnerToTheQuote()
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest("Ada", "Hello");

        // Act
        var (quote, _) = validator.Validate(request, new QuoteOwner("https://issuer.test", "subject-9"));

        // Assert
        quote!.CreatedByIssuer.Should().Be("https://issuer.test");
        quote.CreatedBySubject.Should().Be("subject-9");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankAuthorAndText_ReturnsNoQuoteAndErrorsForBothFields(string? blank)
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest(blank, blank);

        // Act
        var (quote, errors) = validator.Validate(request, new QuoteOwner("iss", "sub"));

        // Assert
        quote.Should().BeNull();
        errors.Keys.Should().BeEquivalentTo("author", "text");
    }

    [Theory]
    [InlineData(null, "Text", "author")]
    [InlineData("", "Text", "author")]
    [InlineData("Author", null, "text")]
    [InlineData("Author", "   ", "text")]
    public void Validate_OnlyOneFieldBlank_ReturnsErrorsForThatFieldOnly(string? author, string? text, string failingField)
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest(author, text);

        // Act
        var (quote, errors) = validator.Validate(request, new QuoteOwner("iss", "sub"));

        // Assert
        quote.Should().BeNull();
        errors.Keys.Should().BeEquivalentTo(failingField);
    }

    [Fact]
    public void Validate_MissingAuthor_ReturnsTheMessagesAsAnArrayUnderTheFieldName()
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest(null, "Text");

        // Act
        var (_, errors) = validator.Validate(request, new QuoteOwner("iss", "sub"));

        // Assert
        errors["author"].Should().Equal("Author is required.");
    }

    [Theory]
    [InlineData(201, 5, "author", "Author must be at most 200 characters.")]
    [InlineData(5, 1001, "text", "Text must be at most 1000 characters.")]
    public void Validate_FieldTooLong_ReturnsLengthMessageForThatField(
        int authorLength, int textLength, string field, string message)
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest(new string('a', authorLength), new string('t', textLength));

        // Act
        var (quote, errors) = validator.Validate(request, new QuoteOwner("iss", "sub"));

        // Assert
        quote.Should().BeNull();
        errors.Should().ContainKey(field).WhoseValue.Should().Equal(message);
        errors.Should().HaveCount(1);
    }

    [Fact]
    public void Validate_NullOwner_ThrowsArgumentNullException()
    {
        // Arrange
        var validator = new QuoteValidator();
        var request = new CreateQuoteRequest("Ada", "Hello");

        // Act
        var act = () => validator.Validate(request, null!);

        // Assert
        act.Should().Throw<ArgumentNullException>();
    }
}
