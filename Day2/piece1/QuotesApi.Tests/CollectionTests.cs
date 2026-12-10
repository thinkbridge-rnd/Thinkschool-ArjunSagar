using QuotesApi.Models;

namespace QuotesApi.Tests;

public class CollectionTests
{
    private static readonly DateTime T = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void AddItem_StoresSuppliedTimestamp()
    {
        var c = new Collection("Favourites", 1);
        c.AddItem(7, T);
        Assert.Equal(T, Assert.Single(c.Items).AddedAt);
    }

    [Fact]
    public void AddItem_Duplicate_Throws()
    {
        var c = new Collection("Favourites", 1);
        c.AddItem(7, T);
        Assert.Throws<InvalidOperationException>(() => c.AddItem(7, T));
    }

    [Fact]
    public void AddItem_MoreThan50_Throws()
    {
        var c = new Collection("Favourites", 1);
        for (var i = 1; i <= 50; i++) c.AddItem(i, T);
        Assert.Throws<InvalidOperationException>(() => c.AddItem(51, T));
    }
}
