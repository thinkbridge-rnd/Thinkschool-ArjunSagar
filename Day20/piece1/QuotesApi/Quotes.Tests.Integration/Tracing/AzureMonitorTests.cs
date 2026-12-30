using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

/// <summary>
/// Azure Monitor wiring without Azure: no Key Vault, no network. Real export is verified manually against Application Insights.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class AzureMonitorTests
{
    private const string FakeConnectionString = "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=http://127.0.0.1:1/";

    private static AzureSettings Settings(bool enabled) =>
        new(enabled, "https://vault.example", "ApplicationInsights-ConnectionString", AzureSettings.AzureCli, null, null);

    [Fact]
    public void Azure_IsOffInTheShippedConfiguration_AndNeverReadsKeyVaultWhenOff()
    {
        using var factory = new QuotesApiFactory();
        var contentRoot = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        var shipped = new ConfigurationBuilder().AddJsonFile(Path.Combine(contentRoot, "appsettings.json")).Build();

        var settings = AzureSettings.From(shipped);

        Assert.False(settings.Enabled);
        Assert.Null(AzureMonitorExtensions.ResolveConnectionString(settings, _ => throw new Exception("Key Vault must not be called")));
    }

    [Fact]
    public void Azure_WhenEnabled_UsesTheVaultSecret_AndFailsFastWithoutLeakingAnything()
    {
        Assert.Equal(FakeConnectionString, AzureMonitorExtensions.ResolveConnectionString(Settings(true), _ => FakeConnectionString));

        var blank = Assert.Throws<InvalidOperationException>(() => AzureMonitorExtensions.ResolveConnectionString(Settings(true), _ => " "));
        var notAConnectionString = Assert.Throws<InvalidOperationException>(() => AzureMonitorExtensions.ResolveConnectionString(Settings(true), _ => "not-it-secret-value"));
        var failed = Assert.Throws<InvalidOperationException>(() => AzureMonitorExtensions.ResolveConnectionString(
            Settings(true), _ => throw new UnauthorizedAccessException("token=SECRET-TOKEN https://vault.example")));

        Assert.DoesNotContain("secret-value", notAConnectionString.Message);
        Assert.Contains("UnauthorizedAccessException", failed.Message); // the type, to help diagnose
        Assert.DoesNotContain("SECRET-TOKEN", failed.Message);
        Assert.Null(failed.InnerException); // the original exception is not attached either
        Assert.NotNull(blank);
    }

    [Fact]
    public async Task ForwardedLogs_ReachTheOpenTelemetryPipelineOnce_WithTheTraceId_WithoutEfSqlLogs_AndWithRedactedExceptions()
    {
        var records = new List<LogRecord>();
        using var factory = new QuotesApiFactory(configureServices: services => services.AddOpenTelemetry().WithLogging(logging =>
            logging.AddProcessor(new AzureMonitorExtensions.RedactExceptionProcessor()).AddInMemoryExporter(records)));
        var traceId = ActivityTraceId.CreateRandom().ToHexString();

        var http = await factory.CreateClient().LoginAsync(factory.Services);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes") { Content = JsonContent.Create(new { author = "A", text = "Hello" }) };
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        (await http.SendAsync(request)).EnsureSuccessStatusCode();

        var loggers = factory.Services.GetRequiredService<ILoggerFactory>();
        loggers.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command").LogWarning("SELECT secret FROM Users");
        loggers.CreateLogger("Test").LogError(new InvalidOperationException("password=hunter2"), "Something failed");
        factory.Services.GetRequiredService<LoggerProvider>().ForceFlush();

        LogRecord[] all;
        lock (records) all = records.ToArray();
        var created = Assert.Single(all, r => r.Body?.StartsWith("Created quote with ID") == true || r.FormattedMessage?.StartsWith("Created quote with ID") == true);
        Assert.Equal(traceId, created.TraceId.ToHexString()); // same trace as the request span and Serilog's top-level TraceId
        Assert.DoesNotContain(all, r => r.CategoryName?.StartsWith("Microsoft.EntityFrameworkCore.Database.Command") == true);

        var failed = Assert.Single(all, r => r.Exception is not null);
        Assert.DoesNotContain("hunter2", failed.Exception!.ToString());
        Assert.DoesNotContain("hunter2", failed.Exception.Message);
        Assert.Contains("InvalidOperationException", failed.Exception.StackTrace); // the type survives
    }
}
