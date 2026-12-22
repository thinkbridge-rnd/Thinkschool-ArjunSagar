using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IQuoteRepository
{
    Task<List<Quote>> GetAllAsync(
        int page, int size, CancellationToken ct);

    Task<Quote?> GetByIdAsync(
        int id, CancellationToken ct);

    /// <summary>The subset of <paramref name="ids"/> that exist and are not soft-deleted, in one query.</summary>
    Task<HashSet<int>> GetExistingIdsAsync(
        IReadOnlyCollection<int> ids, CancellationToken ct);

    Task<Quote> CreateAsync(
        Quote quote, CancellationToken ct);

    Task<bool> DeleteAsync(
        int id, CancellationToken ct);
}