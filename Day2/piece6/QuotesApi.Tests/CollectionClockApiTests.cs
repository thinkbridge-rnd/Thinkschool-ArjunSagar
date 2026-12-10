using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public sealed class ClockApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"quotes-test-{Guid.NewGuid():N}.db");

    public FakeClock Clock { get; } = new(TestAuth.NowTruncatedToSecond()); // framework JWT validation uses real time, so the fake clock starts at "now"

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestAuth.Configure(builder, _dbPath);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(Clock);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}

public class CollectionClockApiTests : IClassFixture<ClockApiFactory>
{
    private readonly ClockApiFactory _factory;

    public CollectionClockApiTests(ClockApiFactory factory) => _factory = factory;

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
        var col = await CreateAsync(http, "/api/collections", new { name = "Favourites", ownerId = 1 });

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
