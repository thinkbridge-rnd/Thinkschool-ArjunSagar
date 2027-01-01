using System.ComponentModel;
using Microsoft.Extensions.Caching.Hybrid;
using QuotesApi.Repositories;

namespace QuotesApi.Caching;

/// <summary>
/// The public fields of a quote. The Quote entity itself must not be cached: it has private setters and hidden owner
/// fields, so it would come back from Redis empty.
/// </summary>
public sealed record CachedQuote(int Id, string Author, string Text);

/// <summary>Marked immutable so that a memory hit returns the same object instead of deserializing a new copy.</summary>
[ImmutableObject(true)]
public sealed record CachedQuotePage(IReadOnlyList<CachedQuote> Quotes);

/// <summary>
/// Pages of GET /api/quotes, in memory and in Redis. Concurrent misses for one key share a single database query, but only
/// within this process: nothing is locked in Redis, so each running instance can make its own query.
/// </summary>
/// <param name="cache">Null when Cache:Enabled is false: HybridCache is not registered then.</param>
public sealed class QuoteListCache(IServiceScopeFactory scopes, ILogger<QuoteListCache> logger, HybridCache? cache = null)
{
    private const string Tag = "quotes";

    private static readonly string[] Tags = [Tag];

    private static readonly HybridCacheEntryOptions Expiry = new()
    {
        LocalCacheExpiration = TimeSpan.FromSeconds(15), // memory
        Expiration = TimeSpan.FromSeconds(60),           // Redis, and the longest a page can be out of date
    };

    public bool Enabled => cache is not null;

    /// <summary>Call only when <see cref="Enabled"/> is true, and with validated paging values, because they form the key.</summary>
    public async Task<IReadOnlyList<CachedQuote>> GetAsync(int page, int size, CancellationToken ct)
    {
        // The list is public and the same for every caller, so nothing about the user belongs in the key.
        var cached = await cache!.GetOrCreateAsync($"quotes:list:v1:{page}:{size}", (scopes, page, size), LoadAsync, Expiry, Tags, ct);

        return cached.Quotes;
    }

    /// <summary>Call after a change to quotes is committed. Never throws: the change is already saved, and pages expire anyway.</summary>
    public async Task InvalidateAsync()
    {
        if (cache is null)
            return;

        try
        {
            // No request token: a caller who disconnects after the commit must not leave the old list in the cache.
            await cache.RemoveByTagAsync(Tag);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Quote list invalidation did not reach Redis; other instances may serve the old list until it expires");
        }
    }

    private static async ValueTask<CachedQuotePage> LoadAsync(
        (IServiceScopeFactory Scopes, int Page, int Size) request, CancellationToken ct)
    {
        // Several requests may be waiting for this query. With the DbContext of the first one, the query would fail for all
        // of them as soon as that request ended early, so it gets a scope of its own.
        await using var scope = request.Scopes.CreateAsyncScope();
        var quotes = await scope.ServiceProvider.GetRequiredService<IQuoteRepository>().GetAllAsync(request.Page, request.Size, ct);

        return new CachedQuotePage(quotes.ConvertAll(q => new CachedQuote(q.Id, q.Author, q.Text)));
    }
}
