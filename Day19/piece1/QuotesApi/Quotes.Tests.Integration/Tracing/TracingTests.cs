using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;

namespace Quotes.Tests.Integration;

/// <summary>
/// OpenTelemetry tracing, verified with in-memory span collection (no Jaeger, no network).
/// Each request carries a known W3C traceparent so the spans and log lines of exactly that request can be picked out.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class TracingTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(useFileDatabase: true);

    public void Dispose() => _factory.Dispose();

    private static string NewTraceId() => ActivityTraceId.CreateRandom().ToHexString();

    private async Task<(HttpResponseMessage Response, string TraceId)> RefreshAsync(HttpClient http, string refreshToken)
    {
        var traceId = NewTraceId();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh") { Content = JsonContent.Create(new { refresh_token = refreshToken }) };
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        return (await http.SendAsync(request), traceId);
    }

    /// <summary>The server span ends just after the response is sent, so wait (briefly) until it has been collected.</summary>
    private async Task<List<Activity>> SpansOfAsync(string traceId)
    {
        for (var i = 0; i < 100; i++)
        {
            List<Activity> spans;
            lock (_factory.Spans) spans = _factory.Spans.Where(a => a.TraceId.ToHexString() == traceId).ToList();
            if (spans.Any(a => a.Kind == ActivityKind.Server)) return spans;
            await Task.Delay(50);
        }
        throw new Xunit.Sdk.XunitException($"No server span was collected for trace {traceId}.");
    }

    private async Task<string> LoginForRefreshTokenAsync()
    {
        await TestAuth.SeedUserAsync(_factory.Services);
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = TestAuth.Email, password = TestAuth.Password });
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refresh_token").GetString()!;
    }

    private static string? Tag(Activity a, string key) => a.GetTagItem(key)?.ToString();

    [Fact]
    public async Task Refresh_ProducesRequestSpan_CustomSpan_AndEfSpans_InOneTrace_WithTheSerilogTraceIdMatching()
    {
        var refresh = await LoginForRefreshTokenAsync();
        var (response, traceId) = await RefreshAsync(_factory.CreateClient(), refresh);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var newRefresh = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refresh_token").GetString()!;

        var spans = await SpansOfAsync(traceId);

        var server = Assert.Single(spans, a => a.Kind == ActivityKind.Server);
        var rotate = Assert.Single(spans, a => a.OperationName == "RefreshToken.Rotate");
        Assert.Equal(server.SpanId, rotate.ParentSpanId); // custom span is a child of the HTTP request span
        Assert.Equal("rotated", Tag(rotate, "refresh.outcome"));
        Assert.NotNull(Tag(rotate, "user.id"));
        Assert.NotNull(Tag(rotate, "refresh.family_id"));

        var ef = spans.Where(a => a.GetTagItem("db.system") is not null || a.GetTagItem("db.system.name") is not null).ToList();
        Assert.NotEmpty(ef);
        Assert.All(ef, a => Assert.Equal(rotate.SpanId, a.ParentSpanId)); // every database span is nested under the rotation span

        // Nothing sensitive or SQL text in any tag of the trace.
        foreach (var span in spans)
            foreach (var tag in span.TagObjects)
            {
                Assert.DoesNotContain(tag.Key, new[] { "db.statement", "db.query.text" });
                var value = tag.Value?.ToString() ?? "";
                Assert.DoesNotContain(refresh, value);
                Assert.DoesNotContain(newRefresh, value);
                Assert.DoesNotContain(TestAuth.Password, value);
            }

        // Serilog's top-level W3C TraceId is the OpenTelemetry trace id; Properties.TraceId remains the separate ASP.NET Core id.
        var rotated = Assert.Single(_factory.Logs.Entries, e => (string?)e.State["{OriginalFormat}"] == "Refresh token rotated. FamilyId={FamilyId} UserId={UserId}");
        Assert.Equal(traceId, rotated.ActivityTraceId);
        var completed = Assert.Single(_factory.Logs.Entries, e => e.State.TryGetValue("RequestPath", out var p) && Equals(p, "/api/auth/refresh") && e.State.ContainsKey("StatusCode"));
        Assert.Equal(traceId, completed.ActivityTraceId);
        Assert.Equal(rotated.TraceId, completed.TraceId);
        Assert.NotEqual(traceId, rotated.TraceId);
    }

    [Fact]
    public async Task Refresh_OutcomeTag_MatchesTheRotationLogic_ForInvalidAndReusedTokens()
    {
        var refresh = await LoginForRefreshTokenAsync();
        var http = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(http, refresh)).Response.StatusCode); // rotates it

        var (reuseResponse, reuseTrace) = await RefreshAsync(http, refresh); // the replaced token again
        var (unknownResponse, unknownTrace) = await RefreshAsync(http, "not-a-real-token");

        Assert.Equal(HttpStatusCode.Unauthorized, reuseResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownResponse.StatusCode);
        var reuse = Assert.Single(await SpansOfAsync(reuseTrace), a => a.OperationName == "RefreshToken.Rotate");
        var unknown = Assert.Single(await SpansOfAsync(unknownTrace), a => a.OperationName == "RefreshToken.Rotate");
        Assert.Equal("reuse_detected", Tag(reuse, "refresh.outcome"));
        Assert.Equal("1", Tag(reuse, "refresh.revoked_count"));
        Assert.Equal("invalid", Tag(unknown, "refresh.outcome"));
        Assert.Null(unknown.GetTagItem("user.id")); // nothing is known about an unknown token
    }

    [Fact]
    public async Task TestHosts_NeverExport_EvenWhenExportAndAnOtlpEndpointAreSetInTheEnvironment()
    {
        using var receiver = new TcpListener(IPAddress.Loopback, 0);
        receiver.Start();
        var endpoint = $"http://127.0.0.1:{((IPEndPoint)receiver.LocalEndpoint).Port}";
        var saved = new[] { "OpenTelemetry__ExportEnabled", "OTEL_EXPORTER_OTLP_ENDPOINT" }.ToDictionary(k => k, Environment.GetEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable("OpenTelemetry__ExportEnabled", "true");
            Environment.SetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT", endpoint);

            using var factory = new QuotesApiFactory(useFileDatabase: true);
            var res = await factory.CreateClient().GetAsync("/api/quotes");
            factory.Services.GetRequiredService<TracerProvider>().ForceFlush(5000); // would connect to the receiver if an exporter existed

            Assert.True(res.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized);
            Assert.False(receiver.Pending(), "A test host tried to export telemetry.");
        }
        finally
        {
            foreach (var (k, v) in saved) Environment.SetEnvironmentVariable(k, v);
        }
    }
}
