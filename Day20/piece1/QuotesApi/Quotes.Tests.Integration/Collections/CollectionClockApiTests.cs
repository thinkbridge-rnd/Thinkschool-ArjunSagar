using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Services;

namespace Quotes.Tests.Integration;

[Collection(IntegrationCollection.Name)]
public class CollectionClockApiTests : IDisposable
{
    // Every test gets its own host, database, clock and clients.
    private readonly QuotesApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static async Task<int> CreateAsync(HttpClient http, string url, object body)
    {
        var res = await http.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static DateTime AddedAt(JsonElement collection, int quoteId) =>
        collection.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("quoteId").GetInt32() == quoteId)
            .GetProperty("addedAt").GetDateTime();

    [Fact]
    public async Task AddItem_UsesInjectedClock_ForTimestamps()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var q1 = await CreateAsync(http, "/api/quotes", new { author = "A", text = "One" });
        var q2 = await CreateAsync(http, "/api/quotes", new { author = "B", text = "Two" });
        var col = await CreateAsync(http, "/api/collections", new { name = "Favourites" });

        var t1 = _factory.Clock.UtcNow;
        Assert.Equal(HttpStatusCode.OK,
            (await http.PostAsJsonAsync($"/api/collections/{col}/items", new { quoteId = q1 })).StatusCode);

        var t2 = t1.AddHours(5);
        _factory.Clock.UtcNow = t2;
        Assert.Equal(HttpStatusCode.OK,
            (await http.PostAsJsonAsync($"/api/collections/{col}/items", new { quoteId = q2 })).StatusCode);

        // Read back through the API (persisted via SQLite, fresh scope/DbContext).
        var stored = await http.GetFromJsonAsync<JsonElement>($"/api/collections/{col}");
        Assert.Equal(t1.UtcDateTime, AddedAt(stored, q1));
        Assert.Equal(t2.UtcDateTime, AddedAt(stored, q2));
    }
}
