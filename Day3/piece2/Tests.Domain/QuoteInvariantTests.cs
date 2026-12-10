using QuotesApi.Models;

namespace Tests.Domain;

public class QuoteInvariantTests
{
    private static readonly QuoteOwner Owner = new("https://issuer.test", "subject-1");

    [Fact]
    public void Create_ValidInput_ReturnsQuote()
    {
        var result = Quote.Create("Author", "Text", Owner);

        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote!.Author.Should().Be("Author");
        result.Quote.Text.Should().Be("Text");
        result.Quote.IsDeleted.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_NullEmptyOrWhitespace_ReturnsErrorForEachField(string? value)
    {
        var result = Quote.Create(value, value, Owner);

        result.IsSuccess.Should().BeFalse();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    [Fact]
    public void Create_AtMaxLengths_Succeeds()
    {
        Quote.Create(new string('a', 200), new string('t', 1000), Owner)
            .IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Create_AuthorOver200_ReturnsAuthorError()
    {
        var result = Quote.Create(new string('a', 201), "Text", Owner);

        result.Errors.Should().ContainSingle(e => e.Field == "author");
    }

    [Fact]
    public void Create_TextOver1000_ReturnsTextError()
    {
        var result = Quote.Create("Author", new string('t', 1001), Owner);

        result.Errors.Should().ContainSingle(e => e.Field == "text");
    }

    [Fact]
    public void Create_TrimsBeforeCheckingLength()
    {
        var result = Quote.Create($"  {new string('a', 200)}  ", $"  {new string('t', 1000)}  ", Owner);

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(200);
        result.Quote.Text.Should().HaveLength(1000);
    }

    [Fact]
    public void Delete_SetsFlag_AndIsIdempotent()
    {
        var quote = Quote.Create("Author", "Text", Owner).Quote!;

        quote.Delete();
        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void Create_StoresCreatorIdentity()
    {
        var quote = Quote.Create("Author", "Text", Owner).Quote!;

        quote.CreatedByIssuer.Should().Be("https://issuer.test");
        quote.CreatedBySubject.Should().Be("subject-1");
        quote.IsOwnedBy(Owner).Should().BeTrue();
    }

    [Fact]
    public void Create_NullOwner_Throws()
    {
        var act = () => Quote.Create("Author", "Text", null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void IsOwnedBy_RequiresBothIssuerAndSubjectToMatch()
    {
        var quote = Quote.Create("Author", "Text", Owner).Quote!;

        quote.IsOwnedBy(new QuoteOwner("https://issuer.test", "subject-2")).Should().BeFalse();
        quote.IsOwnedBy(new QuoteOwner("https://other.test", "subject-1")).Should().BeFalse();
        quote.IsOwnedBy(new QuoteOwner("https://issuer.test", "SUBJECT-1")).Should().BeFalse();
        quote.IsOwnedBy(null).Should().BeFalse();
    }

    [Theory]
    [InlineData("", "s")]
    [InlineData("i", " ")]
    public void QuoteOwner_RejectsEmptyParts(string issuer, string subject)
    {
        var act = () => new QuoteOwner(issuer, subject);

        act.Should().Throw<ArgumentException>();
    }
}
