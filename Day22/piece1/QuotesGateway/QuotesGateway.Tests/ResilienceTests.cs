using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace QuotesGateway.Tests;

/// <summary>The real gateway and its real Polly pipeline; only QuotesApi is a fake that each test controls.</summary>
public class ResilienceTests(ITestOutputHelper output)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10); // far below HttpClient's 100 s

    private static HttpResponseMessage Answer(HttpStatusCode status, int? retryAfter = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent("[]", Encoding.UTF8, "application/json") };
        if (retryAfter is { } seconds) response.Headers.RetryAfter = new(TimeSpan.FromSeconds(seconds));
        return response;
    }

    private static Task<HttpResponseMessage> Reply(HttpStatusCode status) => Task.FromResult(Answer(status));

    private static async Task<HttpResponseMessage> Hang(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        throw new UnreachableException();
    }

    private static Action<QuotesApiResilienceOptions> Quick(Action<QuotesApiResilienceOptions>? change = null) => o =>
    {
        o.RetryDelay = TimeSpan.FromMilliseconds(1);
        change?.Invoke(o);
    };

    private static GatewayFactory Gateway(FakeApi api, Action<QuotesApiResilienceOptions> options, CapturedLogs? logs = null) =>
        new(api, new FakeCredential(() => "token"), resilience: options, logs: logs);

    private static Task<HttpResponseMessage> Get(HttpClient http) => http.GetAsync("/api/quotes").WaitAsync(Limit);

    private static Task<HttpResponseMessage> Post(HttpClient http) =>
        http.PostAsync("/api/quotes", new StringContent("{}", Encoding.UTF8, "application/json")).WaitAsync(Limit);

    // ---- Retry ----

    [Theory]
    [InlineData(503)]
    [InlineData(502)]
    [InlineData(504)]
    [InlineData(408)]
    [InlineData(0)] // no connection
    public async Task Get_TransientFailures_AreRetried_UntilItSucceeds(int failure)
    {
        var api = new FakeApi((call, _) => call == 3 ? Reply(HttpStatusCode.OK)
            : failure == 0 ? throw new HttpRequestException("refused") : Reply((HttpStatusCode)failure));
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(), logs);

        Assert.Equal(HttpStatusCode.OK, (await Get(gateway.CreateClient())).StatusCode);
        Assert.Equal(3, api.Calls);
        Assert.Equal(2, logs.Count("QuotesApi retry"));
    }

    [Fact]
    public async Task Get_StopsAfterTwoRetries()
    {
        var api = new FakeApi((_, _) => Reply(HttpStatusCode.ServiceUnavailable));
        await using var gateway = Gateway(api, Quick());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Get(gateway.CreateClient())).StatusCode);
        Assert.Equal(3, api.Calls);
    }

    [Theory]
    [InlineData("POST", 503, null)] // may already have saved the quote
    [InlineData("POST", 502, null)]
    [InlineData("POST", 0, null)]
    [InlineData("GET", 500, null)]
    [InlineData("GET", 404, null)]
    [InlineData("GET", 503, 60)]    // the API said when to come back: the browser is told, nobody waits here
    public async Task NotRetried(string method, int status, int? retryAfter)
    {
        var api = new FakeApi((_, _) => status == 0 ? throw new HttpRequestException("refused")
            : Task.FromResult(Answer((HttpStatusCode)status, retryAfter)));
        await using var gateway = Gateway(api, Quick());
        using var http = gateway.CreateClient();

        var response = await (method == "GET" ? Get(http) : Post(http));

        Assert.Equal(status == 0 ? 502 : status, (int)response.StatusCode);
        Assert.Equal(retryAfter, response.Headers.RetryAfter?.Delta?.TotalSeconds);
        Assert.Equal(1, api.Calls);
    }

    [Fact]
    public async Task Repeated429_IsNeverRetried_AndNeverOpensTheCircuit()
    {
        var api = new FakeApi((call, _) => Reply(call <= 30 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK));
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, _ => { }, logs); // production settings: 10 counted failures would open it
        using var http = gateway.CreateClient();

        for (var i = 0; i < 30; i++)
            Assert.Equal(HttpStatusCode.TooManyRequests, (await Get(http)).StatusCode);

        Assert.Equal(30, api.Calls); // one attempt each
        Assert.Equal(HttpStatusCode.OK, (await Get(http)).StatusCode);
        Assert.Equal(0, logs.Count("QuotesApi"));
    }

    [Fact]
    public async Task CallersWhoLeave_AreNotRetried_AndDoNotOpenTheCircuit()
    {
        var left = new SemaphoreSlim(0);
        var api = new FakeApi(async (call, ct) =>
        {
            if (call > 4) return Answer(HttpStatusCode.OK);
            try { return await Hang(ct); }
            finally { left.Release(); }
        });
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(o => o.MinimumAttempts = 2), logs);
        using var http = gateway.CreateClient();

        for (var i = 1; i <= 4; i++)
        {
            using var browser = new CancellationTokenSource();
            var call = http.GetAsync("/api/quotes", browser.Token);
            await api.WaitForCallsAsync(i);
            browser.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
            Assert.True(await left.WaitAsync(Limit)); // the call to the API was cancelled as well
        }

        Assert.Equal(HttpStatusCode.OK, (await Get(http)).StatusCode);
        Assert.Equal(5, api.Calls);
        Assert.Equal(0, logs.Count("QuotesApi"));
    }

    // ---- Timeout ----

    [Fact]
    public async Task HungAttempt_IsCutOff_AndAGetTriesAgain()
    {
        var api = new FakeApi((call, ct) => call == 1 ? Hang(ct) : Reply(HttpStatusCode.OK));
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(o => o.AttemptTimeout = TimeSpan.FromMilliseconds(200)), logs);

        Assert.Equal(HttpStatusCode.OK, (await Get(gateway.CreateClient())).StatusCode);
        Assert.Equal(2, api.Calls);
        Assert.Equal(1, logs.Count("attempt timeout"));
    }

    [Fact]
    public async Task StalledBody_AfterTheHeaders_IsCutOffByPolly()
    {
        var body = new InterruptedBody("[{"u8.ToArray(), stall: true);
        var api = new FakeApi((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(o => o.AttemptTimeout = TimeSpan.FromMilliseconds(200)), logs);

        var response = await Post(gateway.CreateClient()); // HttpClient.Timeout is still 100 s here, so only Polly can end this

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.True(body.Stalled.Task.IsCompleted); // the headers had arrived and the body was being read
        await body.Cancelled.Task.WaitAsync(Limit);
        Assert.Equal(1, logs.Count("attempt timeout"));
        Assert.Equal(1, api.Calls);
    }

    [Fact]
    public async Task TotalTimeout_EndsTheCall_BeforeTheRetriesAreUsedUp()
    {
        var api = new FakeApi((_, ct) => Hang(ct));
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(o =>
        {
            o.AttemptTimeout = TimeSpan.FromMilliseconds(600);
            o.TotalTimeout = TimeSpan.FromMilliseconds(900);
        }), logs);

        Assert.Equal(HttpStatusCode.GatewayTimeout, (await Get(gateway.CreateClient())).StatusCode);
        Assert.InRange(api.Calls, 1, 2); // three attempts were allowed, but there was no time for the third
        Assert.Equal(1, logs.Count("total timeout"));
    }

    // ---- Bulkhead ----

    [Fact]
    public async Task Bulkhead_RefusesTheNextCall_WithoutSendingIt_AndFreesPlacesAgain()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new FakeApi(async (_, ct) => { await release.Task.WaitAsync(ct); return Answer(HttpStatusCode.OK); });
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, _ => { }, logs); // production settings: 50 places, no queue
        using var http = gateway.CreateClient();

        var inside = Enumerable.Range(0, 50).Select(_ => Get(http)).ToArray();
        await api.WaitForCallsAsync(50);

        var refused = await Get(http);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal(1, refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds);
        Assert.Equal(50, api.Calls);
        Assert.Equal(1, logs.Count("bulkhead full"));

        release.SetResult();
        Assert.All(await Task.WhenAll(inside), r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(HttpStatusCode.OK, (await Get(http)).StatusCode);
        Assert.Equal(50, api.MostAtOnce);
    }

    // ---- Circuit breaker ----

    /// <summary>The proof for the assignment: production settings and a real clock, so it takes about 15 seconds.</summary>
    [Fact]
    public async Task Circuit_OpensUnderSustainedFailure_ThenHalfOpens_AndRecovers()
    {
        var healthy = false;
        var api = new FakeApi((_, _) => Reply(healthy ? HttpStatusCode.OK : HttpStatusCode.ServiceUnavailable));
        var logs = new CapturedLogs(output);
        using var metrics = new CircuitMetrics();
        await using var gateway = Gateway(api, _ => { }, logs);
        using var http = gateway.CreateClient();
        http.DefaultRequestHeaders.Add("Origin", GatewayFactory.Origin);
        Assert.Equal(TimeSpan.FromSeconds(100), gateway.Services.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(QuotesApiProxy)).Timeout);

        logs.Note("QuotesApi starts failing");
        for (var i = 1; i <= 10; i++)
        {
            Assert.Equal(0, logs.Count("circuit OPEN"));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(http)).StatusCode); // POST: exactly one attempt each
        }
        var sinceOpen = Stopwatch.StartNew();
        Assert.Equal(1, logs.Count("circuit OPEN"));
        Assert.Equal(10, api.Calls);

        var refused = await Get(http);
        logs.Note($"GET -> {(int)refused.StatusCode}, Retry-After: {refused.Headers.RetryAfter}, calls that reached QuotesApi: {api.Calls}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 5, 15); // above the Angular app's 4 s limit
        Assert.Contains("Retry-After", refused.Headers.GetValues("Access-Control-Expose-Headers")); // so the app can read it
        Assert.Equal(10, api.Calls);

        healthy = true;
        logs.Note("QuotesApi is healthy again, but the break is not over");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Get(http)).StatusCode);
        Assert.Equal(10, api.Calls);
        Assert.Equal(0, logs.Count("HALF-OPEN"));

        await Task.Delay(TimeSpan.FromSeconds(15.2) - sinceOpen.Elapsed);

        var trial = await Get(http);
        logs.Note($"GET -> {(int)trial.StatusCode}, calls that reached QuotesApi: {api.Calls}");
        Assert.Equal(HttpStatusCode.OK, trial.StatusCode);
        Assert.Equal(11, api.Calls);

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.OK, (await Get(http)).StatusCode);
        logs.Note($"5 more GETs -> 200, calls that reached QuotesApi: {api.Calls}");
        Assert.Equal(16, api.Calls);

        Assert.Equal(["OnCircuitOpened", "OnCircuitHalfOpened", "OnCircuitClosed"], metrics.Events);
        output.WriteLine("Polly metric resilience.polly.strategy.events: " + string.Join(", ", metrics.Events.Select(e => $"{e}=1")));
    }

    [Fact]
    public async Task HalfOpen_LetsOneTrialThrough_AndAFailedTrialOpensTheCircuitAgain()
    {
        var trial = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var api = new FakeApi((call, _) => call <= 2 ? Reply(HttpStatusCode.InternalServerError) : trial.Task);
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(o => { o.MinimumAttempts = 2; o.BreakDuration = TimeSpan.FromSeconds(1); }), logs);
        using var http = gateway.CreateClient();
        await Post(http);
        await Post(http);
        await Task.Delay(1100);

        var first = Post(http);
        await api.WaitForCallsAsync(3);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(http)).StatusCode); // refused while the trial runs
        Assert.Equal(3, api.Calls);

        trial.SetResult(Answer(HttpStatusCode.InternalServerError));
        Assert.Equal(HttpStatusCode.InternalServerError, (await first).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post(http)).StatusCode);
        Assert.Equal(3, api.Calls);
        Assert.Equal(2, logs.Count("circuit OPEN"));
        Assert.Equal(0, logs.Count("circuit CLOSED"));
    }

    /// <summary>A known limit of Polly, recorded here: whatever is not a failure counts as a successful trial.</summary>
    [Fact]
    public async Task TrialWhoseCallerLeaves_ClosesTheCircuit()
    {
        var api = new FakeApi((call, ct) => call <= 2 ? Reply(HttpStatusCode.InternalServerError) : Hang(ct));
        var logs = new CapturedLogs();
        await using var gateway = Gateway(api, Quick(o => { o.MinimumAttempts = 2; o.BreakDuration = TimeSpan.FromMilliseconds(500); }), logs);
        using var http = gateway.CreateClient();
        await Post(http);
        await Post(http);
        await Task.Delay(600);

        using var browser = new CancellationTokenSource();
        var call = http.GetAsync("/api/quotes", browser.Token);
        await api.WaitForCallsAsync(3);
        browser.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);

        Assert.True(SpinWait.SpinUntil(() => logs.Count("circuit CLOSED") == 1, Limit));
    }

    // ---- Helpers ----

    private sealed class FakeApi(Func<int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        private int _calls, _active, _most;

        public int Calls => Volatile.Read(ref _calls);
        public int MostAtOnce => Volatile.Read(ref _most);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var active = Interlocked.Increment(ref _active);
            for (var most = MostAtOnce; active > most; most = MostAtOnce)
                Interlocked.CompareExchange(ref _most, active, most);
            try { return await answer(Interlocked.Increment(ref _calls), ct); }
            finally { Interlocked.Decrement(ref _active); }
        }

        public async Task WaitForCallsAsync(int count)
        {
            using var limit = new CancellationTokenSource(Limit);
            while (Calls < count) await Task.Delay(5, limit.Token);
        }
    }

    /// <summary>Keeps the gateway's own log lines and, for the proof, prints them with the time.</summary>
    private sealed class CapturedLogs(ITestOutputHelper? output = null) : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public int Count(string text) => _lines.Count(line => line.Contains(text));
        public void Note(string text) => output?.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  ---- {text}");

        public ILogger CreateLogger(string category) =>
            category.StartsWith("QuotesGateway") ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? e, Func<TState, Exception?, string> format)
        {
            _lines.Enqueue(format(state, e));
            output?.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {level,-11} {format(state, e)}");
        }

        public bool IsEnabled(LogLevel level) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }
    }

    /// <summary>Listens to the counter that Polly publishes itself.</summary>
    private sealed class CircuitMetrics : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentQueue<string> _events = new();

        public CircuitMetrics()
        {
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument is { Meter.Name: "Polly", Name: "resilience.polly.strategy.events" }) listener.EnableMeasurementEvents(instrument);
            };
            _listener.SetMeasurementEventCallback<int>((_, _, tags, _) =>
            {
                foreach (var tag in tags)
                    if (tag is { Key: "event.name", Value: string name } && name.Contains("Circuit")) _events.Enqueue(name);
            });
            _listener.Start();
        }

        public string[] Events => [.. _events];
        public void Dispose() => _listener.Dispose();
    }
}
