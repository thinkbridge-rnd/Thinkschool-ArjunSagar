using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Quotes.Tests.Integration;

/// <summary>Collection endpoint success/failure paths not covered by the authorization matrix: lookup and item validation.</summary>
[Collection(IntegrationCollection.Name)]
public class CollectionApiTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    private static async Task<int> CreateAsync(HttpClient http, string url, object body)
    {
        var res = await http.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task AssertProblemAsync(HttpResponseMessage res, HttpStatusCode status)
    {
        Assert.Equal(status, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal((int)status, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task GetCollection_Missing_Returns404()
    {
        var res = await _factory.CreateClient().GetAsync("/api/collections/987654");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task GetCollection_SoftDeletedQuote_KeepsItemAndLogsIntegrityWarning()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var kept = await CreateAsync(http, "/api/quotes", new { author = "A", text = "Kept" });
        var deleted = await CreateAsync(http, "/api/quotes", new { author = "B", text = "Deleted" });
        var collection = await CreateAsync(http, "/api/collections", new { name = "Favourites" });
        var url = $"/api/collections/{collection}/items";
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(url, new { quoteId = kept })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(url, new { quoteId = deleted })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/quotes/{deleted}")).StatusCode);

        var res = await _factory.CreateClient().GetAsync($"/api/collections/{collection}");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var items = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items");
        Assert.Equal(new[] { kept, deleted }, items.EnumerateArray().Select(i => i.GetProperty("quoteId").GetInt32()).ToArray());
        var warning = Assert.Single(_factory.Logs.Entries, e => e.Message.Contains("whose quote no longer exists"));
        Assert.Equal(1, Convert.ToInt32(warning.State["MissingCount"]));
        Assert.Equal(collection, Convert.ToInt32(warning.State["CollectionId"]));
    }

    [Fact]
    public async Task AddItem_UnknownQuote_Returns404ProblemDetails()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var collection = await CreateAsync(http, "/api/collections", new { name = "Favourites" });

        var res = await http.PostAsJsonAsync($"/api/collections/{collection}/items", new { quoteId = 987654 });

        await AssertProblemAsync(res, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AddItem_SameQuoteTwice_Returns400ProblemDetails()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var quote = await CreateAsync(http, "/api/quotes", new { author = "A", text = "Hello" });
        var collection = await CreateAsync(http, "/api/collections", new { name = "Favourites" });
        var url = $"/api/collections/{collection}/items";
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(url, new { quoteId = quote })).StatusCode);

        var res = await http.PostAsJsonAsync(url, new { quoteId = quote });

        await AssertProblemAsync(res, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns400ProblemDetails_AndChangesNothing()
    {
        // Bug protected: the domain's "not in this collection" error escaping as an unhandled 500.
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var inCollection = await CreateAsync(http, "/api/quotes", new { author = "A", text = "Member" });
        var other = await CreateAsync(http, "/api/quotes", new { author = "B", text = "Not a member" });
        var collection = await CreateAsync(http, "/api/collections", new { name = "Favourites" });
        Assert.Equal(HttpStatusCode.OK,
            (await http.PostAsJsonAsync($"/api/collections/{collection}/items", new { quoteId = inCollection })).StatusCode);

        var res = await http.DeleteAsync($"/api/collections/{collection}/items/{other}");

        await AssertProblemAsync(res, HttpStatusCode.BadRequest);
        Assert.Contains("does not exist in this collection", await res.Content.ReadAsStringAsync());
        var after = await http.GetFromJsonAsync<JsonElement>($"/api/collections/{collection}");
        Assert.Equal(inCollection, after.GetProperty("items")[0].GetProperty("quoteId").GetInt32());
        Assert.Equal(1, after.GetProperty("items").GetArrayLength());
    }
}
