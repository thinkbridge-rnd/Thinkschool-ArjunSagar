using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Retry;

namespace QuotesApi.Extensions;

/// <summary>
/// Resilience settings of the Entra backchannel (OIDC discovery document and signing keys). The defaults are the production values;
/// there is deliberately no appsettings section. Tests replace them (Configure&lt;EntraBackchannelResilienceOptions&gt;) to run in milliseconds.
/// </summary>
public sealed class EntraBackchannelResilienceOptions
{
    /// <summary>Budget for the whole operation: every attempt, every backoff delay and any Retry-After wait.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Limit for one attempt, so a single hung request cannot use the whole budget.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(3);

    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>Initial delay; exponential (x2) with jitter, so roughly 0.5 s, 1 s, 2 s.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    public double FailureRatio { get; set; } = 0.5;
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Entra is queried rarely (the metadata is cached), so the library default of 100 would never trip.</summary>
    public int MinimumThroughput { get; set; } = 10;

    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(30);
}

public static class EntraBackchannel
{
    public const string ClientName = "entra-backchannel";

    /// <summary>
    /// Registers the named HttpClient used by the Entra JwtBearer handler (see <see cref="AuthExtensions"/>) to download the tenant's
    /// OIDC metadata and signing keys. Pipeline, outermost first: total timeout, retry, circuit breaker, per-attempt timeout.
    /// The total timeout is outermost so retries and their delays can never exceed it. Retries cover transient failures only
    /// (connection errors, attempt timeouts, 5xx, 408 and 429, honouring Retry-After) and never unsafe methods; a cancelled
    /// request is never retried. Nothing is swallowed: after the last retry the failing response or exception goes back to the caller.
    /// </summary>
    public static IHttpClientBuilder AddEntraBackchannelClient(this IServiceCollection services)
    {
        services.AddOptions<EntraBackchannelResilienceOptions>();

        // JwtBearer keeps this one HttpClient for the life of the app, so connections are recycled to follow DNS changes.
        var client = services.AddHttpClient(ClientName)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

        client.AddResilienceHandler(ClientName, (pipeline, context) =>
        {
            var options = context.ServiceProvider.GetRequiredService<IOptions<EntraBackchannelResilienceOptions>>().Value;
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("QuotesApi.EntraBackchannel");

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions
            {
                Timeout = options.TotalTimeout,
                OnTimeout = args =>
                {
                    logger.LogWarning("Entra backchannel call stopped by the total timeout of {TimeoutMs} ms", args.Timeout.TotalMilliseconds);
                    return default;
                },
            });

            var retry = new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = options.MaxRetryAttempts,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = options.RetryDelay,
                ShouldRetryAfterHeader = true, // a 429/503 Retry-After replaces the backoff delay; the total timeout still bounds it
                OnRetry = args =>
                {
                    // Only the method, host, attempt, outcome and delay are logged: never headers (Authorization), query strings, tokens or bodies.
                    var request = args.Context.GetRequestMessage();
                    logger.LogWarning(
                        "Entra backchannel retry {Attempt} of {MaxAttempts} for {Method} {Host} after {Outcome}; waiting {DelayMs} ms",
                        args.AttemptNumber + 1,
                        options.MaxRetryAttempts,
                        request?.Method.Method ?? "GET",
                        request?.RequestUri?.Host ?? "unknown",
                        args.Outcome.Exception is { } ex ? ex.GetType().Name : $"HTTP {(int)args.Outcome.Result!.StatusCode}",
                        args.RetryDelay.TotalMilliseconds);
                    return default;
                },
            };
            retry.DisableForUnsafeHttpMethods();
            pipeline.AddRetry(retry);

            pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = options.FailureRatio,
                SamplingDuration = options.SamplingDuration,
                MinimumThroughput = options.MinimumThroughput,
                BreakDuration = options.BreakDuration,
                OnOpened = args =>
                {
                    logger.LogError("Entra backchannel circuit opened for {BreakMs} ms; calls fail fast until it recovers", args.BreakDuration.TotalMilliseconds);
                    return default;
                },
                OnHalfOpened = _ =>
                {
                    logger.LogWarning("Entra backchannel circuit half-open; the next call is a probe");
                    return default;
                },
                OnClosed = _ =>
                {
                    logger.LogInformation("Entra backchannel circuit closed");
                    return default;
                },
            });

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions { Timeout = options.AttemptTimeout });
        });

        return client;
    }
}
