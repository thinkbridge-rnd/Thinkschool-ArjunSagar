using QuotesApi.Caching;
using StackExchange.Redis;

namespace QuotesApi.Extensions;

public static class CachingExtensions
{
    /// <summary>HybridCache and the Redis client exist only when Cache:Enabled is true.</summary>
    public static IServiceCollection AddQuoteListCache(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<QuoteListCache>();

        var settings = configuration.GetSection(CacheOptions.SectionName).Get<CacheOptions>() ?? new CacheOptions();
        if (!settings.Enabled)
            return services;

        var connectionString = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:Redis is required when Cache:Enabled is true.");

        // Redis is optional at run time. The API starts without it, and a failed call is treated as a miss after a short wait.
        var redis = ConfigurationOptions.Parse(connectionString);
        redis.AbortOnConnectFail = false;
        redis.ConnectTimeout = 1000;
        redis.AsyncTimeout = 500;
        redis.SyncTimeout = 500;
        redis.BacklogPolicy = BacklogPolicy.FailFast; // while disconnected, fail at once instead of queueing until the timeout

        services.AddStackExchangeRedisCache(options =>
        {
            options.ConfigurationOptions = redis;
            options.InstanceName = "quotes-api:";
        });
        services.AddHybridCache(); // uses the registered IDistributedCache (Redis) as its second level

        return services;
    }
}
