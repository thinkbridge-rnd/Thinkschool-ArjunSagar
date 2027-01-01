using QuotesApi.Models;

namespace Quotes.Tests.Unit.Models;

public class CollectionTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ctor_NullEmptyOrWhitespaceName_Throws(string? name)
    {
        // Arrange
        var owner = new QuoteOwner("issuer", "subject");

        // Act
        var act = () => new Collection(name!, owner);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*3-80*");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(81)]
    public void Ctor_NameLengthOutsideAllowedRange_Throws(int length)
    {
        // Arrange
        var owner = new QuoteOwner("issuer", "subject");
        var name = new string('a', length);

        // Act
        var act = () => new Collection(name, owner);

        // Assert
        act.Should().Throw<ArgumentException>().WithMessage("*3-80*");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(80)]
    public void Ctor_NameLengthAtAllowedBoundary_Succeeds(int length)
    {
        // Arrange
        var owner = new QuoteOwner("issuer", "subject");
        var name = new string('a', length);

        // Act
        var collection = new Collection(name, owner);

        // Assert
        collection.Name.Should().HaveLength(length);
    }

    [Fact]
    public void Ctor_PaddedName_TrimsAndMeasuresTheTrimmedLength()
    {
        // Arrange
        var owner = new QuoteOwner("issuer", "subject");

        // Act
        var collection = new Collection("  abc  ", owner);
        var act = () => new Collection("  ab  ", owner);

        // Assert
        collection.Name.Should().Be("abc");
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Ctor_NullOwner_ThrowsArgumentNullException()
    {
        // Arrange
        QuoteOwner owner = null!;

        // Act
        var act = () => new Collection("Favourites", owner);

        // Assert
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Ctor_ValidOwner_RecordsOwnerIdentity()
    {
        // Arrange
        var owner = new QuoteOwner("issuer", "subject");

        // Act
        var collection = new Collection("Favourites", owner);

        // Assert
        collection.CreatedByIssuer.Should().Be("issuer");
        collection.CreatedBySubject.Should().Be("subject");
        collection.IsOwnedBy(new QuoteOwner("issuer", "subject")).Should().BeTrue();
    }

    [Theory]
    [InlineData("issuer", "other")]
    [InlineData("other", "subject")]
    [InlineData("ISSUER", "subject")]
    [InlineData("issuer", "SUBJECT")]
    public void IsOwnedBy_AnyPartDiffers_ReturnsFalse(string issuer, string subject)
    {
        // Arrange
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));

        // Act
        var owned = collection.IsOwnedBy(new QuoteOwner(issuer, subject));

        // Assert
        owned.Should().BeFalse();
    }

    [Fact]
    public void IsOwnedBy_NullCaller_ReturnsFalse()
    {
        // Arrange
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));

        // Act
        var owned = collection.IsOwnedBy(null);

        // Assert
        owned.Should().BeFalse();
    }

    [Fact]
    public void AddItem_NewQuote_StoresQuoteIdAndSuppliedTimestamp()
    {
        // Arrange
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));
        var addedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        // Act
        collection.AddItem(7, addedAt);

        // Assert
        collection.Items.Should().ContainSingle().Which.Should().Be(new CollectionItem(7, addedAt));
    }

    [Fact]
    public void AddItem_FiftyFirstItem_Throws()
    {
        // Arrange
        var addedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));
        for (var quoteId = 1; quoteId <= 50; quoteId++)
            collection.AddItem(quoteId, addedAt);

        // Act
        var act = () => collection.AddItem(51, addedAt);

        // Assert
        collection.Items.Should().HaveCount(50);
        act.Should().Throw<InvalidOperationException>().WithMessage("*50*");
    }

    [Fact]
    public void AddItem_DuplicateQuoteId_Throws()
    {
        // Arrange
        var addedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));
        collection.AddItem(7, addedAt);

        // Act
        var act = () => collection.AddItem(7, addedAt);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*already exists*");
        collection.Items.Should().HaveCount(1);
    }

    [Fact]
    public void RemoveItem_QuoteNotInCollection_Throws()
    {
        // Arrange
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));

        // Act
        var act = () => collection.RemoveItem(7);

        // Assert
        act.Should().Throw<InvalidOperationException>().WithMessage("*does not exist*");
    }

    [Fact]
    public void RemoveItem_ExistingQuote_LeavesCollectionEmpty()
    {
        // Arrange
        var collection = new Collection("Favourites", new QuoteOwner("issuer", "subject"));
        collection.AddItem(7, new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc));

        // Act
        collection.RemoveItem(7);

        // Assert
        collection.Items.Should().BeEmpty();
    }
}
