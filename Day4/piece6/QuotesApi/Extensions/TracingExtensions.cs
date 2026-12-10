using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace QuotesApi.Extensions;

public static class TracingExtensions
{
    // Tags the EF Core instrumentation may add that carry SQL text. This beta has no option to switch it off.
    private static readonly string[] SqlTextTags = ["db.statement", "db.query.text"];

    /// <summary>
    /// Registers OpenTelemetry tracing: ASP.NET Core, EF Core and HttpClient instrumentation plus the application's own
    /// <see cref="Telemetry.Source"/>. The OTLP exporter is only added when "OpenTelemetry:ExportEnabled" is true
    /// (Development turns it on; appsettings.json, CI and the test hosts leave it off), so nothing is sent anywhere by default.
    /// </summary>
    public static IServiceCollection AddQuotesTracing(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection("OpenTelemetry");
        var serviceName = section["ServiceName"] ?? "QuotesApi";
        var export = section.GetValue<bool>("ExportEnabled");
        var configuredEndpoint = section["OtlpEndpoint"];
        // The Azure Monitor distro registers its own ASP.NET Core and HttpClient instrumentation; adding ours too would duplicate spans.
        var azure = configuration.GetValue<bool>("Azure:Enabled");

        services.AddOpenTelemetry().WithTracing(tracing =>
        {
            tracing
                .ConfigureResource(r => r.AddService(serviceName))
                .AddSource(Telemetry.SourceName)
                // Only the duration of each command is wanted. Query parameter values stay off (the default).
                .AddEntityFrameworkCoreInstrumentation()
                .AddProcessor(new StripSqlTextProcessor()); // before the exporter, so SQL text is never exported

            if (!azure)
                tracing.AddAspNetCoreInstrumentation().AddHttpClientInstrumentation();

            if (export)
            {
                tracing.AddOtlpExporter(options =>
                {
                    // The standard OTEL_EXPORTER_OTLP_* variables win over the file setting.
                    if (Uri.TryCreate(configuredEndpoint, UriKind.Absolute, out var uri) && !HasOtelEndpointVariable())
                        options.Endpoint = uri;
                });
            }
        });

        return services;
    }

    private static bool HasOtelEndpointVariable() =>
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT"))
        || !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_TRACES_ENDPOINT"));

    /// <summary>
    /// Keeps SQL text out of telemetry. The span name becomes "SELECT main" (SQL verb + database name) so the
    /// commands in a trace are told apart; the statement itself, its tables and its parameter values are not exported.
    /// </summary>
    private sealed class StripSqlTextProcessor : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity activity)
        {
            var sql = SqlTextTags.Select(t => activity.GetTagItem(t) as string).FirstOrDefault(v => v is not null)?.TrimStart();
            if (sql is not null && sql.IndexOf(' ') is var end and > 0)
                activity.DisplayName = $"{sql[..end].ToUpperInvariant()} {activity.DisplayName}";

            foreach (var tag in SqlTextTags)
                activity.SetTag(tag, null);
        }
    }
}
