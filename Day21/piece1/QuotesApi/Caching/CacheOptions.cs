namespace QuotesApi.Caching;

public sealed class CacheOptions
{
    public const string SectionName = "Cache";

    /// <summary>Caches the quote list in memory and in Redis. When false, every request reads the database.</summary>
    public bool Enabled { get; init; }
}
