using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace Quotes.Tests.Integration;

/// <summary>
/// Soft-delete outcomes at the repository, and the endpoint's behaviour when a quote is deleted by someone else
/// between its ownership check and its own delete.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class QuoteRepositoryDeleteTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(configureServices: s =>
    {
        s.RemoveAll<IQuoteRepository>();
        s.AddScoped<IQuoteRepository, RacingQuoteRepository>();
    });

    public QuoteRepositoryDeleteTests() => _factory.CreateClient();

    public void Dispose() => _factory.Dispose();

    private async Task<int> InsertQuoteAsync(AsyncServiceScope scope)
    {
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var quote = Quote.Create("Author", "Text", new QuoteOwner("https://issuer.test", "owner-1")).Quote!;
        await new QuoteRepository(db, _factory.Clock).CreateAsync(quote, default);
        return quote.Id;
    }

    [Fact]
    public async Task Delete_ExistingQuote_ReturnsTrue_AndSoftDeletesTheRow()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var id = await InsertQuoteAsync(scope);
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var deleted = await new QuoteRepository(db, _factory.Clock).DeleteAsync(id, default);

        Assert.True(deleted);
        Assert.True((await db.Quotes.IgnoreQueryFilters().AsNoTracking().SingleAsync(q => q.Id == id)).IsDeleted);
    }

    [Fact]
    public async Task Delete_UnknownId_ReturnsFalse_AndChangesNothing()
    {
        // Bug protected: reporting success for a quote that never existed (the caller would answer 204 instead of 404).
        await using var scope = _factory.Services.CreateAsyncScope();
        var existing = await InsertQuoteAsync(scope);
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var deleted = await new QuoteRepository(db, _factory.Clock).DeleteAsync(987654, default);

        Assert.False(deleted);
        Assert.False((await db.Quotes.IgnoreQueryFilters().AsNoTracking().SingleAsync(q => q.Id == existing)).IsDeleted);
    }

    [Fact]
    public async Task Delete_AlreadySoftDeletedQuote_ReturnsFalse_SoASecondDeleteIsNotReportedAsSuccess()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var id = await InsertQuoteAsync(scope);
        var repository = new QuoteRepository(scope.ServiceProvider.GetRequiredService<QuotesDbContext>(), _factory.Clock);
        Assert.True(await repository.DeleteAsync(id, default));

        Assert.False(await repository.DeleteAsync(id, default));
    }

    [Fact]
    public async Task DeleteEndpoint_QuoteDeletedByAnotherRequestMidFlight_Returns404_AndDoesNotLogADeletion()
    {
        // Bug protected: ignoring the repository's result would answer 204 and log "Deleted quote" for a delete
        // this request did not perform. RacingQuoteRepository deletes the quote through a second DbContext after the
        // endpoint's lookup and ownership check, exactly when a concurrent DELETE would.
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        var created = await http.PostAsJsonAsync("/api/quotes", new { author = "A", text = "Racy" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var res = await http.DeleteAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.DoesNotContain(_factory.Logs.Entries, e => e.Message.Contains("Deleted quote with ID"));
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        Assert.True((await db.Quotes.IgnoreQueryFilters().AsNoTracking().SingleAsync(q => q.Id == id)).IsDeleted);
    }

    /// <summary>The real repository, except that DeleteAsync first lets a competing request delete the same quote.</summary>
    private sealed class RacingQuoteRepository(QuotesDbContext db, IClock clock, IServiceScopeFactory scopes) : IQuoteRepository
    {
        private readonly QuoteRepository _inner = new(db, clock);

        public Task<List<Quote>> GetAllAsync(int page, int size, CancellationToken ct) => _inner.GetAllAsync(page, size, ct);
        public Task<Quote?> GetByIdAsync(int id, CancellationToken ct) => _inner.GetByIdAsync(id, ct);
        public Task<HashSet<int>> GetExistingIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct) => _inner.GetExistingIdsAsync(ids, ct);
        public Task<Quote> CreateAsync(Quote quote, CancellationToken ct) => _inner.CreateAsync(quote, ct);

        public async Task<bool> DeleteAsync(int id, CancellationToken ct)
        {
            await using (var other = scopes.CreateAsyncScope())
            {
                var competing = new QuoteRepository(other.ServiceProvider.GetRequiredService<QuotesDbContext>(), clock);
                if (!await competing.DeleteAsync(id, ct)) throw new InvalidOperationException("The competing delete should win.");
            }
            return await _inner.DeleteAsync(id, ct);
        }
    }
}
