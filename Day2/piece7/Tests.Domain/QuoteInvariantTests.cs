using QuotesApi.Models;

namespace Tests.Domain;

public class QuoteInvariantTests
{
    [Fact]
    public void Create_ValidInput_ReturnsQuote()
    {
        var result = Quote.Create("Author", "Text");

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
        var result = Quote.Create(value, value);

        result.IsSuccess.Should().BeFalse();
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("author", "text");
    }

    [Fact]
    public void Create_AtMaxLengths_Succeeds()
    {
        Quote.Create(new string('a', 200), new string('t', 1000))
            .IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Create_AuthorOver200_ReturnsAuthorError()
    {
        var result = Quote.Create(new string('a', 201), "Text");

        result.Errors.Should().ContainSingle(e => e.Field == "author");
    }

    [Fact]
    public void Create_TextOver1000_ReturnsTextError()
    {
        var result = Quote.Create("Author", new string('t', 1001));

        result.Errors.Should().ContainSingle(e => e.Field == "text");
    }

    [Fact]
    public void Create_TrimsBeforeCheckingLength()
    {
        var result = Quote.Create($"  {new string('a', 200)}  ", $"  {new string('t', 1000)}  ");

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(200);
        result.Quote.Text.Should().HaveLength(1000);
    }

    [Fact]
    public void Delete_SetsFlag_AndIsIdempotent()
    {
        var quote = Quote.Create("Author", "Text").Quote!;

        quote.Delete();
        quote.Delete();

        quote.IsDeleted.Should().BeTrue();
    }
}
