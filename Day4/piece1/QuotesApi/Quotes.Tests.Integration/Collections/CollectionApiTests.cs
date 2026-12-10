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
}
