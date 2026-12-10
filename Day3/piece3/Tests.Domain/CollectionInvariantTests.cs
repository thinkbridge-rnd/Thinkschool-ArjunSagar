using QuotesApi.Models;

namespace Tests.Domain;

public class CollectionInvariantTests
{
    private static readonly DateTime T = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly QuoteOwner Owner = new("issuer", "subject");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Ctor_NullEmptyOrWhitespaceName_Throws(string? name)
    {
        var act = () => new Collection(name!, Owner);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Ctor_NameShorterThan3_Throws()
    {
        var act = () => new Collection("ab", Owner);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Ctor_NameOf3Characters_Succeeds()
    {
        var c = new Collection("abc", Owner);

        c.Name.Should().Be("abc");
    }

    [Fact]
    public void Ctor_NameOf80Characters_Succeeds()
    {
        var c = new Collection(new string('a', 80), Owner);

        c.Name.Should().HaveLength(80);
    }

    [Fact]
    public void Ctor_NameLongerThan80_Throws()
    {
        var act = () => new Collection(new string('a', 81), Owner);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AddItem_51stItem_Throws()
    {
        var c = new Collection("Favourites", Owner);
        for (var i = 1; i <= 50; i++) c.AddItem(i, T);
        c.Items.Should().HaveCount(50);

        var act = () => c.AddItem(51, T);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddItem_DuplicateQuoteId_Throws()
    {
        var c = new Collection("Favourites", Owner);
        c.AddItem(7, T);

        var act = () => c.AddItem(7, T);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RemoveItem_Nonexistent_Throws()
    {
        var c = new Collection("Favourites", Owner);

        var act = () => c.RemoveItem(7);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddThenRemoveItem_LeavesCollectionEmpty()
    {
        var c = new Collection("Favourites", Owner);
        c.AddItem(7, T);

        c.RemoveItem(7);

        c.Items.Should().BeEmpty();
    }

    [Fact]
    public void Ctor_NullOwner_Throws()
    {
        var act = () => new Collection("Favourites", null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Ctor_RecordsOwnerIdentity_AndIsOwnedByMatchesBothIssuerAndSubject()
    {
        var c = new Collection("Favourites", Owner);

        c.CreatedByIssuer.Should().Be("issuer");
        c.CreatedBySubject.Should().Be("subject");
        c.IsOwnedBy(new QuoteOwner("issuer", "subject")).Should().BeTrue();
        c.IsOwnedBy(new QuoteOwner("issuer", "other")).Should().BeFalse();
        c.IsOwnedBy(new QuoteOwner("other", "subject")).Should().BeFalse();
        c.IsOwnedBy(new QuoteOwner("ISSUER", "subject")).Should().BeFalse(); // ordinal, case-sensitive
        c.IsOwnedBy(null).Should().BeFalse();
    }
}
