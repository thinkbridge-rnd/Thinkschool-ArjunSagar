using System.Net;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.Timeout;

namespace QuotesGateway;

/// <summary>Limits for calls to QuotesApi. The defaults are the production values; only tests replace them.</summary>
public sealed class QuotesApiResilienceOptions
{
    /// <summary>Bulkhead: calls in progress at once. There is no queue; the next caller is refused immediately.</summary>
    public int MaxConcurrentCalls { get; set; } = 50;

    /// <summary>Budget for all attempts and the waits between them. Shorter than HttpClient.Timeout (100 s), so Polly decides first.</summary>
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>A maximum, not a promise: a retry only runs while TotalTimeout has time left. After two 45 s timeouts nothing is left.</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>First wait; it doubles each time and has jitter, so about 0.5 s and then 1 s.</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    public double FailureRatio { get; set; } = 0.5;

    /// <summary>Twice AttemptTimeout, so slow failures still fall into one window.</summary>
    public TimeSpan SamplingDuration { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>One click is at most 9 attempts (3 from the browser times 3 here), so it cannot open the circuit alone.</summary>
    public int MinimumAttempts { get; set; } = 10;

    public TimeSpan BreakDuration { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Must allow a cold start of QuotesApi, measured at about 28 s.</summary>
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(45);
}

public static class QuotesApiResilience
{
    /// <summary>Outermost first: bulkhead, total timeout, retry, circuit breaker, attempt timeout, body buffering, network.</summary>
    public static IHttpClientBuilder AddQuotesApiResilience(this IHttpClientBuilder client)
    {
        client.AddResilienceHandler("quotes-api", (pipeline, context) =>
        {
            var options = context.ServiceProvider.GetRequiredService<IOptions<QuotesApiResilienceOptions>>().Value;
            var logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("QuotesGateway.Resilience");

            pipeline.AddConcurrencyLimiter(permitLimit: options.MaxConcurrentCalls, queueLimit: 0);

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions
            {
                Timeout = options.TotalTimeout,
                OnTimeout = args =>
                {
                    logger.LogWarning("QuotesApi call stopped by the total timeout of {TimeoutMs} ms", args.Timeout.TotalMilliseconds);
                    return default;
                },
            });

            pipeline.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = options.MaxRetries,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = options.RetryDelay,
                ShouldHandle = args => ValueTask.FromResult(
                    args.Context.GetRequestMessage()?.Method == HttpMethod.Get && IsRetryable(args.Outcome)),
                OnRetry = args =>
                {
                    logger.LogWarning("QuotesApi retry {Attempt} of at most {MaxRetries} after {Outcome}; waiting {DelayMs:F0} ms",
                        args.AttemptNumber + 1, options.MaxRetries, Describe(args.Outcome), args.RetryDelay.TotalMilliseconds);
                    return default;
                },
            });

            // Inside the retry, so it counts every attempt. Shared by all routes: they all need the same API.
            pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = options.FailureRatio,
                SamplingDuration = options.SamplingDuration,
                MinimumThroughput = options.MinimumAttempts,
                BreakDuration = options.BreakDuration,
                ShouldHandle = args => ValueTask.FromResult(IsApiFailure(args.Outcome)),
                OnOpened = args =>
                {
                    logger.LogError("QuotesApi circuit OPEN for {BreakMs} ms after {Outcome}; calls are refused without reaching the API",
                        args.BreakDuration.TotalMilliseconds, Describe(args.Outcome));
                    return default;
                },
                OnHalfOpened = _ =>
                {
                    logger.LogWarning("QuotesApi circuit HALF-OPEN; one trial call is let through");
                    return default;
                },
                OnClosed = _ =>
                {
                    logger.LogInformation("QuotesApi circuit CLOSED; calls flow normally");
                    return default;
                },
            });

            pipeline.AddTimeout(new HttpTimeoutStrategyOptions
            {
                Timeout = options.AttemptTimeout,
                OnTimeout = args =>
                {
                    logger.LogWarning("QuotesApi attempt stopped by the attempt timeout of {TimeoutMs} ms", args.Timeout.TotalMilliseconds);
                    return default;
                },
            });
        });

        // Added after the pipeline, so it runs inside it.
        return client.AddHttpMessageHandler(() => new BufferResponseHandler());
    }

    /// <summary>The API is unhealthy. 429 is not: it answered, and throttling must not cut everybody off. Neither is a caller who left.</summary>
    private static bool IsApiFailure(Outcome<HttpResponseMessage> outcome) => outcome switch
    {
        { Exception: HttpRequestException or TimeoutRejectedException } => true,
        { Result.StatusCode: HttpStatusCode.RequestTimeout or >= HttpStatusCode.InternalServerError } => true,
        _ => false,
    };

    /// <summary>
    /// Failures that another attempt may fix. A 500 is probably a bug and would fail again. If the API says when to come back
    /// (Retry-After), that is passed on to the browser, which obeys it, instead of waiting here and holding a bulkhead place.
    /// </summary>
    private static bool IsRetryable(Outcome<HttpResponseMessage> outcome) => outcome switch
    {
        { Exception: HttpRequestException or TimeoutRejectedException } => true,
        { Result: { Headers.RetryAfter: null, StatusCode: HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout } } => true,
        _ => false,
    };

    private static string Describe(Outcome<HttpResponseMessage> outcome) =>
        outcome.Exception?.GetType().Name ?? $"HTTP {(int)outcome.Result!.StatusCode}";

    /// <summary>
    /// Reads the whole (small) body inside the pipeline. HttpClient would read it after the pipeline has finished, where a body
    /// that stalls or breaks off is not covered by Polly's timeout, retry or circuit breaker.
    /// </summary>
    private sealed class BufferResponseHandler : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            try
            {
                await response.Content.LoadIntoBufferAsync(ct);
                return response;
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }
    }
}
