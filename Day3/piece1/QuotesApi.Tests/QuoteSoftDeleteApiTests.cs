using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;

namespace QuotesApi.Tests;

public sealed class QuoteApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"quotes-softdelete-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        TestAuth.Configure(builder, _dbPath);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}

public class QuoteSoftDeleteApiTests : IClassFixture<QuoteApiFactory>
{
    private readonly QuoteApiFactory _factory;

    public QuoteSoftDeleteApiTests(QuoteApiFactory factory) => _factory = factory;

    private static async Task<int> CreateAsync(HttpClient http, string url, object body)
    {
        var res = await http.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    [Fact]
    public async Task Delete_SoftDeletes_HidesFromQueries_AndKeepsRow()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var id = await CreateAsync(http, "/api/quotes", new { author = "A", text = "Gone soon" });
        var collectionId = await CreateAsync(http, "/api/collections", new { name = "Favourites", ownerId = 1 });

        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/quotes/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/quotes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.DeleteAsync($"/api/quotes/{id}")).StatusCode);

        var list = await http.GetFromJsonAsync<JsonElement>("/api/quotes?page=1&size=100");
        Assert.DoesNotContain(list.EnumerateArray(), q => q.GetProperty("id").GetInt32() == id);

        var add = await http.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId = id });
        Assert.Equal(HttpStatusCode.NotFound, add.StatusCode);

        // Distinguish soft from physical deletion: the row must still exist.
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var row = await db.Quotes.IgnoreQueryFilters().SingleAsync(q => q.Id == id);
        Assert.True(row.IsDeleted);
        Assert.False(await db.Quotes.AnyAsync(q => q.Id == id));
    }

    [Theory]
    [InlineData("   ", "Text", "author")]
    [InlineData("Author", "", "text")]
    public async Task Create_BlankField_ReturnsValidationProblem(string author, string text, string field)
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var res = await http.PostAsJsonAsync("/api/quotes", new { author, text });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Create_TooLongFields_ReturnsValidationProblem()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var res = await http.PostAsJsonAsync("/api/quotes",
            new { author = new string('a', 201), text = new string('t', 1001) });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var errors = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errors.TryGetProperty("author", out _));
        Assert.True(errors.TryGetProperty("text", out _));
    }
}
