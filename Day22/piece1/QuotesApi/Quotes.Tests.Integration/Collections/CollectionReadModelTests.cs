using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Collections.Commands;
using QuotesApi.Collections.Queries;
using QuotesApi.Data;

namespace Quotes.Tests.Integration;

/// <summary>Counts every command EF sends, so a test can prove a read is a single statement (no N+1).</summary>
public sealed class CommandCounter : DbCommandInterceptor
{
    private int _count;
    public int Count => Volatile.Read(ref _count);
    public void Reset() => Interlocked.Exchange(ref _count, 0);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _count);
        return base.ReaderExecutingAsync(command, eventData, result, ct);
    }
}

/// <summary>Collection read models: GET /api/collections/{id} (unchanged contract) and GET /api/collections/{id}/details.</summary>
[Collection(IntegrationCollection.Name)]
public class CollectionReadModelTests : IDisposable
{
    private readonly CommandCounter _commands = new();
    private readonly QuotesApiFactory _factory;

    public CollectionReadModelTests()
    {
        _factory = new QuotesApiFactory(configureServices: s =>
        {
            s.ConfigureDbContext<QuotesDbContext>(o => o.AddInterceptors(_commands));
            s.ConfigureDbContext<SqlServerQuotesDbContext>(o => o.AddInterceptors(_commands));
        });
    }

    public void Dispose() => _factory.Dispose();

    private static async Task<int> CreateAsync(HttpClient http, string url, object body)
    {
        var res = await http.PostAsJsonAsync(url, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static async Task AddAsync(HttpClient http, int collection, int quote) =>
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"/api/collections/{collection}/items", new { quoteId = quote })).StatusCode);

    private static string[] Names(JsonElement e) => e.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    /// <summary>A collection holding, in this add order: quote 3rd-created, 1st-created (live), then a soft-deleted quote.</summary>
    private async Task<(HttpClient Http, int Collection, int Live1, int Live2, int Deleted)> SeedAsync()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var live1 = await CreateAsync(http, "/api/quotes", new { author = "Ada", text = "First" });
        var live2 = await CreateAsync(http, "/api/quotes", new { author = "Bob", text = "Second" });
        var deleted = await CreateAsync(http, "/api/quotes", new { author = "Eve", text = "Secret deleted text" });
        var collection = await CreateAsync(http, "/api/collections", new { name = "Favourites" });
        // Added out of id order on purpose: the response must be ordered by quote id regardless.
        await AddAsync(http, collection, deleted);
        await AddAsync(http, collection, live2);
        await AddAsync(http, collection, live1);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"/api/quotes/{deleted}")).StatusCode);
        return (http, collection, live1, live2, deleted);
    }

    [Fact]
    public async Task Get_KeepsExactContract_AndOrdersItemsByQuoteId_InOneCommand()
    {
        var s = await SeedAsync();
        _commands.Reset();

        var res = await _factory.CreateClient().GetAsync($"/api/collections/{s.Collection}");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, _commands.Count);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "id", "items", "name" }, Names(body));
        Assert.Equal("Favourites", body.GetProperty("name").GetString());
        var items = body.GetProperty("items").EnumerateArray().ToArray();
        Assert.All(items, i => Assert.Equal(new[] { "addedAt", "quoteId" }, Names(i)));
        Assert.Equal(new[] { s.Live1, s.Live2, s.Deleted }, items.Select(i => i.GetProperty("quoteId").GetInt32()).ToArray());
    }

    [Fact]
    public async Task Details_ReturnsDenormalizedItems_AndNeverExposesDeletedQuoteContent()
    {
        var s = await SeedAsync();
        _commands.Reset();

        var res = await _factory.CreateClient().GetAsync($"/api/collections/{s.Collection}/details");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, _commands.Count);
        var raw = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Secret deleted text", raw);
        Assert.DoesNotContain("Eve", raw);
        var body = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(new[] { "id", "itemCount", "items", "name" }, Names(body));
        Assert.Equal(s.Collection, body.GetProperty("id").GetInt32());
        Assert.Equal(3, body.GetProperty("itemCount").GetInt32());
        var items = body.GetProperty("items").EnumerateArray().ToArray();
        Assert.All(items, i => Assert.Equal(new[] { "addedAt", "author", "isAvailable", "quoteId", "text" }, Names(i)));
        Assert.Equal(new[] { s.Live1, s.Live2, s.Deleted }, items.Select(i => i.GetProperty("quoteId").GetInt32()).ToArray());
        Assert.Equal(("Ada", "First", true), (items[0].GetProperty("author").GetString(), items[0].GetProperty("text").GetString(), items[0].GetProperty("isAvailable").GetBoolean()));
        Assert.Equal(("Bob", "Second", true), (items[1].GetProperty("author").GetString(), items[1].GetProperty("text").GetString(), items[1].GetProperty("isAvailable").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("author").ValueKind);
        Assert.Equal(JsonValueKind.Null, items[2].GetProperty("text").ValueKind);
        Assert.False(items[2].GetProperty("isAvailable").GetBoolean());
    }

    [Fact]
    public async Task Details_ItemReferencingAQuoteThatNeverExisted_IsKeptAsUnavailable()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var collection = await CreateAsync(http, "/api/collections", new { name = "Dangling" });
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
            var entity = await db.Collections.SingleAsync(c => c.Id == collection);
            entity.AddItem(424242, DateTime.UtcNow); // no such quote (the schema has no foreign key to Quotes)
            await db.SaveChangesAsync();
        }

        var body = await _factory.CreateClient().GetFromJsonAsync<JsonElement>($"/api/collections/{collection}/details");

        var item = Assert.Single(body.GetProperty("items").EnumerateArray());
        Assert.Equal(424242, item.GetProperty("quoteId").GetInt32());
        Assert.False(item.GetProperty("isAvailable").GetBoolean());
        Assert.Equal(JsonValueKind.Null, item.GetProperty("author").ValueKind);
        Assert.Equal(JsonValueKind.Null, item.GetProperty("text").ValueKind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/details")]
    public async Task EmptyCollection_ReturnsNoItems_InOneCommand_WithoutWarning(string suffix)
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var collection = await CreateAsync(http, "/api/collections", new { name = "Empty" });
        _commands.Reset();

        var res = await _factory.CreateClient().GetAsync($"/api/collections/{collection}{suffix}");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, _commands.Count);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(body.GetProperty("items").EnumerateArray());
        if (suffix == "/details") Assert.Equal(0, body.GetProperty("itemCount").GetInt32());
        Assert.DoesNotContain(_factory.Logs.Entries, e => e.Message.Contains("whose quote no longer exists"));
    }

    [Fact]
    public async Task Details_MissingCollection_Returns404()
    {
        var res = await _factory.CreateClient().GetAsync("/api/collections/987654/details");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("/details")]
    public async Task Read_LogsIntegrityWarning_WithSameMessageAndProperties(string suffix)
    {
        var s = await SeedAsync(); // one soft-deleted quote

        var res = await _factory.CreateClient().GetAsync($"/api/collections/{s.Collection}{suffix}");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var warning = Assert.Single(_factory.Logs.Entries, e => e.Message.Contains("whose quote no longer exists"));
        Assert.Equal(1, Convert.ToInt32(warning.State["MissingCount"]));
        Assert.Equal(s.Collection, Convert.ToInt32(warning.State["CollectionId"]));
        Assert.Equal("QuotesApi.Models.Collection", warning.State["SourceContext"]);
    }

    [Fact]
    public async Task Read_CostsOneCommand_NoMatterHowManyItems()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var collection = await CreateAsync(http, "/api/collections", new { name = "Many" });
        for (var n = 0; n < 12; n++)
            await AddAsync(http, collection, await CreateAsync(http, "/api/quotes", new { author = "A" + n, text = "T" + n }));
        _commands.Reset();

        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().GetAsync($"/api/collections/{collection}")).StatusCode);
        Assert.Equal(1, _commands.Count);
        _commands.Reset();
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().GetAsync($"/api/collections/{collection}/details")).StatusCode);
        Assert.Equal(1, _commands.Count);
    }

    [Fact]
    public async Task Details_IsPublic_AndNeverExposesOwnership()
    {
        var s = await SeedAsync();

        var res = await _factory.CreateClient().GetAsync($"/api/collections/{s.Collection}/details"); // anonymous client

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var raw = await res.Content.ReadAsStringAsync();
        Assert.DoesNotContain("createdBy", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("owner", raw, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Queries_WithAnAlreadyCancelledToken_ThrowOperationCanceled()
    {
        var s = await SeedAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.Send(new GetCollectionQuery(s.Collection), cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sender.Send(new GetCollectionDetailsQuery(s.Collection), cts.Token));
    }

    [Fact]
    public void EveryCollectionHandler_IsRegistered()
    {
        using var scope = _factory.Services.CreateScope();
        var p = scope.ServiceProvider;

        Assert.IsType<CreateCollectionHandler>(p.GetRequiredService<IRequestHandler<CreateCollectionCommand, QuotesApi.Collections.CollectionCommandResult>>());
        Assert.IsType<AddCollectionItemHandler>(p.GetRequiredService<IRequestHandler<AddCollectionItemCommand, QuotesApi.Collections.CollectionCommandResult>>());
        Assert.IsType<RemoveCollectionItemHandler>(p.GetRequiredService<IRequestHandler<RemoveCollectionItemCommand, QuotesApi.Collections.CollectionCommandResult>>());
        Assert.IsType<GetCollectionHandler>(p.GetRequiredService<IRequestHandler<GetCollectionQuery, QuotesApi.Collections.CollectionView?>>());
        Assert.IsType<GetCollectionDetailsHandler>(p.GetRequiredService<IRequestHandler<GetCollectionDetailsQuery, QuotesApi.Collections.CollectionDetailsView?>>());
    }

    [Fact]
    public void Projections_TranslateToOneLeftJoinStatement_OnSqlServer()
    {
        // Generates SQL only: a SQL Server context is built against an address nothing listens on and no connection is ever opened.
        var options = new DbContextOptionsBuilder<SqlServerQuotesDbContext>()
            .UseSqlServer("Server=127.0.0.1,1;Database=NeverConnected;User Id=x;Password=x;TrustServerCertificate=true").Options;
        using var db = new SqlServerQuotesDbContext(options);

        foreach (var sql in new[] { GetCollectionDetailsHandler.Build(db, 1).ToQueryString(), GetCollectionHandler.Build(db, 1).ToQueryString() })
        {
            Assert.Contains("LEFT JOIN", sql);
            Assert.Contains("[IsDeleted] = CAST(0 AS bit)", sql); // the soft-delete filter sits on the joined quotes
            Assert.Contains("ORDER BY", sql);
        }
    }
}
