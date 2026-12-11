using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Polly.CircuitBreaker;
using Polly.Timeout;
using QuotesApi.Extensions;
using Serilog;
using Xunit.Abstractions;

namespace Quotes.Tests.Integration;

/// <summary>
/// The Entra backchannel pipeline (total timeout, retry, circuit breaker, attempt timeout) built by the production registration
/// <see cref="EntraBackchannel.AddEntraBackchannelClient"/>, driven by a scripted fake handler: no network, delays of milliseconds.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class EntraBackchannelResilienceTests(ITestOutputHelper output)
{
    private const string Url = "https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration";

    /// <summary>Scripted primary handler. The script gets the 1-based call number and decides the response (or throws).</summary>
    private sealed class FakeHandler(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> script) : HttpMessageHandler
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            script(Interlocked.Increment(ref _calls), request, ct);
    }

    private static HttpResponseMessage Respond(HttpStatusCode status, string body = "secret-response-body") =>
        new(status) { Content = new StringContent(body) };

    /// <summary>A provider with the production registration, millisecond delays, and logs captured through the existing sink at the production level (Information).</summary>
    private static (HttpClient Client, CapturingLogSink Logs, ServiceProvider Provider) Build(
        FakeHandler handler, Action<EntraBackchannelResilienceOptions>? configure = null)
    {
        var logs = new CapturingLogSink();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddSerilog(new LoggerConfiguration().MinimumLevel.Information().WriteTo.Sink(logs).CreateLogger(), dispose: true));
        services.Configure<EntraBackchannelResilienceOptions>(o =>
        {
            o.RetryDelay = TimeSpan.FromMilliseconds(1);
            o.TotalTimeout = TimeSpan.FromSeconds(30);
            o.AttemptTimeout = TimeSpan.FromSeconds(10);
            configure?.Invoke(o);
        });
        services.AddEntraBackchannelClient();
        services.AddHttpClient(EntraBackchannel.ClientName).ConfigurePrimaryHttpMessageHandler(() => handler); // the test replaces only the network
        var provider = services.BuildServiceProvider();
        return (provider.GetRequiredService<IHttpClientFactory>().CreateClient(EntraBackchannel.ClientName), logs, provider);
    }

    private static HttpRequestMessage Get()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Authorization = new("Bearer", "secret-token-value");
        return request;
    }

    private void Show(CapturingLogSink logs)
    {
        foreach (var e in logs.Entries)
            output.WriteLine($"{e.Level}: {e.Message}   [{string.Join(", ", e.State.Where(p => p.Key != "{OriginalFormat}").Select(p => $"{p.Key}={p.Value}"))}]");
    }

    private static void AssertNoSecretsLogged(CapturingLogSink logs)
    {
        foreach (var e in logs.Entries)
        {
            Assert.DoesNotContain("secret-token-value", e.Message);
            Assert.DoesNotContain("secret-response-body", e.Message);
            Assert.DoesNotContain(e.State, p => p.Value is string s && (s.Contains("secret-token-value") || s.Contains("secret-response-body")));
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, null)]
    [InlineData(HttpStatusCode.TooManyRequests, 1)] // Retry-After: 1 second replaces the backoff delay
    public async Task TransientFailureThenSuccess_IsRetriedAndLogged(HttpStatusCode failure, int? retryAfterSeconds)
    {
        var handler = new FakeHandler((call, _, _) =>
        {
            if (call > 1) return Task.FromResult(Respond(HttpStatusCode.OK, "ok"));
            var response = Respond(failure);
            if (retryAfterSeconds is { } s) response.Headers.RetryAfter = new(TimeSpan.FromSeconds(s));
            return Task.FromResult(response);
        });
        var (client, logs, provider) = Build(handler);
        using var _ = provider;

        var response = await client.SendAsync(Get());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, handler.Calls);
        Show(logs);
        var retry = Assert.Single(logs.Entries, e => e.Message.Contains("Entra backchannel retry"));
        Assert.Equal(LogLevel.Warning, retry.Level);
        Assert.Equal(1, Convert.ToInt32(retry.State["Attempt"]));
        Assert.Equal(3, Convert.ToInt32(retry.State["MaxAttempts"]));
        Assert.Equal("GET", retry.State["Method"]);
        Assert.Equal("login.microsoftonline.com", retry.State["Host"]);
        Assert.Equal($"HTTP {(int)failure}", retry.State["Outcome"]);
        if (retryAfterSeconds is { } expected)
            Assert.Equal(expected * 1000d, Convert.ToDouble(retry.State["DelayMs"])); // Retry-After honoured
        AssertNoSecretsLogged(logs);
    }

    [Theory]
    [InlineData("GET", HttpStatusCode.NotFound)]            // not transient
    [InlineData("POST", HttpStatusCode.ServiceUnavailable)] // transient status, but an unsafe method is never retried
    public async Task NonTransientOrUnsafe_IsNotRetried_AndTheResponseIsReturned(string method, HttpStatusCode status)
    {
        var handler = new FakeHandler((_, _, _) => Task.FromResult(Respond(status)));
        var (client, logs, provider) = Build(handler);
        using var _ = provider;

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), Url));

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(1, handler.Calls);
        Assert.DoesNotContain(logs.Entries, e => e.Message.Contains("Entra backchannel retry"));
    }

    [Fact]
    public async Task ExhaustedRetries_ReturnTheLastFailure_AndLogEveryRetry()
    {
        var handler = new FakeHandler((_, _, _) => Task.FromResult(Respond(HttpStatusCode.ServiceUnavailable)));
        var (client, logs, provider) = Build(handler);
        using var _ = provider;

        var response = await client.SendAsync(Get());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode); // surfaced, not swallowed
        Assert.Equal(4, handler.Calls);                                       // 1 call + 3 retries
        var attempts = logs.Entries.Where(e => e.Message.Contains("Entra backchannel retry")).Select(e => Convert.ToInt32(e.State["Attempt"]));
        Assert.Equal(new[] { 1, 2, 3 }, attempts);
    }

    [Fact]
    public async Task CircuitBreaker_OpensAfterRepeatedFailures_AndFailsFastWithoutCallingTheService()
    {
        var handler = new FakeHandler((_, _, _) => Task.FromResult(Respond(HttpStatusCode.ServiceUnavailable)));
        var (client, logs, provider) = Build(handler, o => { o.MinimumThroughput = 4; o.FailureRatio = 0.5; });
        using var _ = provider;

        await client.SendAsync(Get());                 // 4 failed attempts reach the minimum throughput and open the circuit
        var callsBefore = handler.Calls;

        await Assert.ThrowsAsync<BrokenCircuitException>(() => client.SendAsync(Get()));

        Assert.Equal(callsBefore, handler.Calls);      // fast failure: the downstream was not called
        Assert.Contains(logs.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("circuit opened"));
    }

    [Fact]
    public async Task TotalTimeout_CoversRetriesAndTheirDelays()
    {
        // Every attempt takes ~200 ms and fails. 4 attempts would need 800 ms, more than the 500 ms budget, so the
        // total timeout must stop the operation. A slow machine only makes fewer attempts fit; it cannot make the test pass wrongly.
        var handler = new FakeHandler(async (_, _, ct) =>
        {
            await Task.Delay(200, ct);
            return Respond(HttpStatusCode.ServiceUnavailable);
        });
        var (client, logs, provider) = Build(handler, o => o.TotalTimeout = TimeSpan.FromMilliseconds(500));
        using var _ = provider;

        await Assert.ThrowsAsync<TimeoutRejectedException>(() => client.SendAsync(Get()));

        Assert.InRange(handler.Calls, 1, 3);
        Assert.Contains(logs.Entries, e => e.Message.Contains("total timeout"));
    }

    [Fact]
    public async Task RetryAfterLongerThanTheTotalBudget_StopsAtTheTotalTimeout()
    {
        var handler = new FakeHandler((_, _, _) =>
        {
            var response = Respond(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(60));
            return Task.FromResult(response);
        });
        var (client, logs, provider) = Build(handler, o => o.TotalTimeout = TimeSpan.FromMilliseconds(300));
        using var _ = provider;

        await Assert.ThrowsAsync<TimeoutRejectedException>(() => client.SendAsync(Get()));

        Assert.Equal(1, handler.Calls); // the 60 s wait never happened: the 300 ms budget ended the operation
    }

    [Fact]
    public async Task EntraHandler_DownloadsItsMetadataAndKeysThroughTheResilientClient()
    {
        // Real host, real JwtBearer handler: the static test configuration is removed so the handler must download the OIDC
        // discovery document and the signing keys. The first discovery call fails (503); the retry succeeds, and the token validates.
        var discovery = 0;
        var keys = 0;
        var handler = new FakeHandler((_, request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/.well-known/openid-configuration"))
            {
                return Task.FromResult(Interlocked.Increment(ref discovery) == 1
                    ? Respond(HttpStatusCode.ServiceUnavailable)
                    : Json($$"""{"issuer":"{{EntraTestAuth.EntraIssuer}}","jwks_uri":"https://login.microsoftonline.com/{{EntraTestAuth.TenantId}}/discovery/v2.0/keys"}"""));
            }
            if (path.EndsWith("/discovery/v2.0/keys"))
            {
                Interlocked.Increment(ref keys);
                var rsa = EntraTestAuth.EntraRsa.ExportParameters(false);
                return Task.FromResult(Json($$"""{"keys":[{"kty":"RSA","use":"sig","alg":"RS256","kid":"test-entra-key","n":"{{Base64UrlEncoder.Encode(rsa.Modulus!)}}","e":"{{Base64UrlEncoder.Encode(rsa.Exponent!)}}"}]}"""));
            }
            return Task.FromResult(Respond(HttpStatusCode.NotFound));
        });

        using var factory = new QuotesApiFactory(entra: true, configureServices: services =>
        {
            services.Configure<EntraBackchannelResilienceOptions>(o => o.RetryDelay = TimeSpan.FromMilliseconds(1));
            services.Configure<JwtBearerOptions>(AuthSchemes.Entra, o => o.Configuration = null); // force a real metadata download
            services.AddHttpClient(EntraBackchannel.ClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        });

        var created = await factory.CreateClient().SendAsync(
            TestAuth.Request(HttpMethod.Post, "/api/quotes", EntraTestAuth.EntraToken(), new { author = "A", text = "Hello" }));
        var discoveryAfterFirstRequest = discovery;
        var keysAfterFirstRequest = keys;
        var forged = await factory.CreateClient().SendAsync(
            TestAuth.Request(HttpMethod.Post, "/api/quotes", EntraTestAuth.EntraToken(signWith: EntraTestAuth.OtherRsa), new { author = "A", text = "Hello" }));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(2, discoveryAfterFirstRequest); // 503, then 200: the retry happened inside the handler's own metadata download
        Assert.Equal(1, keysAfterFirstRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode); // validation is as strict as before
        Assert.Contains(factory.Logs.Entries, e => e.Message.Contains("Entra backchannel retry 1 of 3"));
    }

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task ProductionConfiguration_NoOverrides_RetriesThreeTimesWithBackoffInsideTheTotalBudget()
    {
        // The production registration with NO option overrides (real 500 ms initial delay, 10 s total, 3 s per attempt). It takes a few
        // seconds because the backoff delays are real; the assertions are about counts and bounds, not exact timing.
        var logs = new CapturingLogSink();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddSerilog(new LoggerConfiguration().WriteTo.Sink(logs).CreateLogger(), dispose: true));
        services.AddEntraBackchannelClient();
        var handler = new FakeHandler((_, _, _) => Task.FromResult(Respond(HttpStatusCode.ServiceUnavailable)));
        services.AddHttpClient(EntraBackchannel.ClientName).ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var provider = services.BuildServiceProvider();

        var o = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<EntraBackchannelResilienceOptions>>().Value;
        Assert.Equal(TimeSpan.FromSeconds(10), o.TotalTimeout);
        Assert.Equal(TimeSpan.FromSeconds(3), o.AttemptTimeout);
        Assert.Equal(3, o.MaxRetryAttempts);
        Assert.Equal(TimeSpan.FromMilliseconds(500), o.RetryDelay);
        Assert.Equal(0.5, o.FailureRatio);
        Assert.Equal(TimeSpan.FromSeconds(30), o.SamplingDuration);
        Assert.Equal(10, o.MinimumThroughput);
        Assert.Equal(TimeSpan.FromSeconds(30), o.BreakDuration);

        var response = await provider.GetRequiredService<IHttpClientFactory>().CreateClient(EntraBackchannel.ClientName).SendAsync(Get());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode); // finished by exhausting the retries, not by the 10 s timeout
        Assert.Equal(4, handler.Calls);
        Show(logs);
        var delays = logs.Entries.Where(e => e.Message.Contains("Entra backchannel retry")).Select(e => Convert.ToDouble(e.State["DelayMs"])).ToArray();
        Assert.Equal(3, delays.Length);
        Assert.All(delays, d => Assert.InRange(d, 1, 5000)); // jittered exponential delays around 0.5 s, 1 s and 2 s
    }
}
