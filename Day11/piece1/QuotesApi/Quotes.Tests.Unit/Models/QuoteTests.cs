using QuotesApi.Models;

namespace Quotes.Tests.Unit.Models;

public class QuoteTests
{
    [Fact]
    public void Create_ValidInput_ReturnsSuccessWithTrimmedValues()
    {
        // Arrange
        var owner = new QuoteOwner("https://issuer.test", "subject-1");

        // Act
        var result = Quote.Create("  Ada Lovelace  ", "  That brain of mine  ", owner);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote!.Author.Should().Be("Ada Lovelace");
        result.Quote.Text.Should().Be("That brain of mine");
        result.Quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void Create_ValidInput_StoresCreatorIdentity()
    {
        // Arrange
        var owner = new QuoteOwner("https://issuer.test", "subject-1");

        // Act
        var quote = Quote.Create("Author", "Text", owner).Quote!;

        // Assert
        quote.CreatedByIssuer.Should().Be("https://issuer.test");
        quote.CreatedBySubject.Should().Be("subject-1");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_BlankAuthor_ReturnsOnlyRequiredAuthorError(string? author)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");

        // Act
        var result = Quote.Create(author, "Text", owner);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle().Which.Should().Be(new QuoteError("author", "Author is required."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_BlankText_ReturnsOnlyRequiredTextError(string? text)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");

        // Act
        var result = Quote.Create("Author", text, owner);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle().Which.Should().Be(new QuoteError("text", "Text is required."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_BlankAuthorAndText_ReturnsAnErrorForEachField(string? value)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");

        // Act
        var result = Quote.Create(value, value, owner);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    public void Create_AuthorWithinMaxLength_Succeeds(int length)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");
        var author = new string('a', length);

        // Act
        var result = Quote.Create(author, "Text", owner);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(length);
    }

    [Theory]
    [InlineData(201)]
    [InlineData(500)]
    public void Create_AuthorOverMaxLength_ReturnsLengthErrorForAuthor(int length)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");
        var author = new string('a', length);

        // Act
        var result = Quote.Create(author, "Text", owner);

        // Assert
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle().Which.Should()
            .Be(new QuoteError("author", "Author must be at most 200 characters."));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void Create_TextWithinMaxLength_Succeeds(int length)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");
        var text = new string('t', length);

        // Act
        var result = Quote.Create("Author", text, owner);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Quote!.Text.Should().HaveLength(length);
    }

    [Theory]
    [InlineData(1001)]
    [InlineData(5000)]
    public void Create_TextOverMaxLength_ReturnsLengthErrorForText(int length)
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");
        var text = new string('t', length);

        // Act
        var result = Quote.Create("Author", text, owner);

        // Assert
        result.Quote.Should().BeNull();
        result.Errors.Should().ContainSingle().Which.Should()
            .Be(new QuoteError("text", "Text must be at most 1000 characters."));
    }

    [Fact]
    public void Create_PaddedValuesThatFitOnceTrimmed_TrimsBeforeCheckingLength()
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");
        var author = $"  {new string('a', 200)}  ";
        var text = $"  {new string('t', 1000)}  ";

        // Act
        var result = Quote.Create(author, text, owner);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(200);
        result.Quote.Text.Should().HaveLength(1000);
    }

    [Fact]
    public void Create_BothFieldsTooLong_ReturnsBothLengthErrors()
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");

        // Act
        var result = Quote.Create(new string('a', 201), new string('t', 1001), owner);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    [Fact]
    public void Create_InvalidAuthorAndTooLongText_ReportsEachFailureModeOnItsOwnField()
    {
        // Arrange
        var owner = new QuoteOwner("iss", "sub");

        // Act
        var result = Quote.Create(" ", new string('t', 1001), owner);

        // Assert
        result.Errors.Should().BeEquivalentTo(new[]
        {
            new QuoteError("author", "Author is required."),
            new QuoteError("text", "Text must be at most 1000 characters."),
        });
    }

    [Fact]
    public void Create_NullOwner_ThrowsArgumentNullException()
    {
        // Arrange
        QuoteOwner owner = null!;

        // Act
        var act = () => Quote.Create("Author", "Text", owner);

        // Assert
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Delete_ActiveQuote_MarksQuoteDeleted()
    {
        // Arrange
        var quote = Quote.Create("Author", "Text", new QuoteOwner("iss", "sub")).Quote!;

        // Act
        quote.Delete();

        // Assert
        quote.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void Delete_AlreadyDeletedQuote_StaysDeleted()
    {
        // Arrange
        var quote = Quote.Create("Author", "Text", new QuoteOwner("iss", "sub")).Quote!;
        quote.Delete();

        // Act
        quote.Delete();

        // Assert
        quote.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void IsOwnedBy_SameIssuerAndSubject_ReturnsTrue()
    {
        // Arrange
        var quote = Quote.Create("Author", "Text", new QuoteOwner("https://issuer.test", "subject-1")).Quote!;

        // Act
        var owned = quote.IsOwnedBy(new QuoteOwner("https://issuer.test", "subject-1"));

        // Assert
        owned.Should().BeTrue();
    }

    [Theory]
    [InlineData("https://issuer.test", "subject-2")]
    [InlineData("https://other.test", "subject-1")]
    [InlineData("https://issuer.test", "SUBJECT-1")]
    [InlineData("HTTPS://ISSUER.TEST", "subject-1")]
    public void IsOwnedBy_AnyPartDiffers_ReturnsFalse(string issuer, string subject)
    {
        // Arrange
        var quote = Quote.Create("Author", "Text", new QuoteOwner("https://issuer.test", "subject-1")).Quote!;

        // Act
        var owned = quote.IsOwnedBy(new QuoteOwner(issuer, subject));

        // Assert
        owned.Should().BeFalse();
    }

    [Fact]
    public void IsOwnedBy_NullCaller_ReturnsFalse()
    {
        // Arrange
        var quote = Quote.Create("Author", "Text", new QuoteOwner("https://issuer.test", "subject-1")).Quote!;

        // Act
        var owned = quote.IsOwnedBy(null);

        // Assert
        owned.Should().BeFalse();
    }
}
