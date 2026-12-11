using QuotesApi.Models;

namespace Quotes.Tests.Unit.Models;

public class QuoteOwnerTests
{
    [Fact]
    public void Ctor_ValidIssuerAndSubject_StoresBoth()
    {
        // Arrange
        const string issuer = "https://issuer.test";
        const string subject = "subject-1";

        // Act
        var owner = new QuoteOwner(issuer, subject);

        // Assert
        owner.Issuer.Should().Be(issuer);
        owner.Subject.Should().Be(subject);
    }

    [Theory]
    [InlineData(null, "s")]
    [InlineData("", "s")]
    [InlineData("  ", "s")]
    [InlineData("i", null)]
    [InlineData("i", "")]
    [InlineData("i", " ")]
    public void Ctor_NullEmptyOrWhitespacePart_Throws(string? issuer, string? subject)
    {
        // Arrange
        // (inputs come from InlineData)

        // Act
        var act = () => new QuoteOwner(issuer!, subject!);

        // Assert
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Equals_SameIssuerAndSubjectInDifferentInstances_AreEqual()
    {
        // Arrange
        var first = new QuoteOwner("iss", "sub");
        var second = new QuoteOwner("iss", "sub");

        // Act
        var equal = first.Equals(second);

        // Assert
        equal.Should().BeTrue();
    }
}
