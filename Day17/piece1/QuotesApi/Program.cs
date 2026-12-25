using QuotesApi.Extensions;
using Serilog;
using Serilog.Context;

var builder = WebApplication.CreateBuilder(args);

// Day 11 profiling mode (off by default). Validated first, before anything can reach a database or Azure.
var profiling = builder.Configuration.GetValue<bool>("Perf:Profiling");
if (profiling)
    PerfEndpointExtensions.RequireLocalProfilingSetup(builder.Configuration);

// Serilog replaces the default logging provider. Levels and the JSON console sink come from the "Serilog" section of
// appsettings*.json; ILogger<T> keeps working everywhere. ReadFrom.Services lets a host (e.g. the tests) add its own
// sinks through DI; production registers none. preserveStaticLogger keeps parallel hosts from sharing Log.Logger.
builder.Host.UseSerilog((context, services, logger) => logger
    .ReadFrom.Configuration(context.Configuration)
    .ReadFrom.Services(services)
    .Enrich.FromLogContext()
    .ForwardToOpenTelemetry(services), preserveStaticLogger: true);

builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddGatewayAuth(builder.Configuration);
builder.Services.AddHealthChecks();
builder.Services.AddQuotesTracing(builder.Configuration);
// After tracing, so the SQL-stripping processor runs before the Azure exporter. Off unless Azure:Enabled (Key Vault + Application Insights).
builder.Services.AddQuotesAzureMonitor(builder.Configuration);
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        // Framework-detected client errors (e.g. a query value that cannot be bound to an int) keep their
        // own 4xx status. Only the generic status text is returned, never the exception message.
        if (context.Exception is BadHttpRequestException bad)
        {
            context.HttpContext.Response.StatusCode = bad.StatusCode;
            context.ProblemDetails.Status = bad.StatusCode;
            context.ProblemDetails.Title = "Bad Request";
            context.ProblemDetails.Detail = null;
        }
    });

var app = builder.Build();

// FIRST in the pipeline, so every log written while handling the request (request logging, exception handling,
// authentication, endpoints, EF Core) carries the same TraceId. next() is awaited inside the using block: the pushed
// property lives in an AsyncLocal, so it must stay open until the whole asynchronous request has finished.
app.Use(async (context, next) =>
{
    using (LogContext.PushProperty("TraceId", context.TraceIdentifier))
        await next(context);
});

// One structured "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed} ms" line per request. Placed
// outside the exception handler so a request that ends in an unhandled exception is still logged, as a 500.
// The logger is taken from DI rather than the static Log.Logger (preserveStaticLogger above leaves that one unconfigured).
app.UseSerilogRequestLogging(options => options.Logger = app.Services.GetRequiredService<Serilog.ILogger>());

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseGatewayAuth(); // which workload is calling; before, and independent of, which user is signed in
app.UseAuthentication();
app.UseAuthorization();

if (profiling)
{
    // Read-only profiling: no migrations, no development-user seeding, no mutation endpoints, loopback peers only.
    app.UseLoopbackOnly();
    app.MapHealthChecks("/health");
    app.MapPerfEndpoints();
}
else
{
    await app.ApplyMigrationsAsync();
    await app.SeedDevUserAsync();
    await app.SeedDemoDataAsync();

    app.MapHealthChecks("/health");
    app.MapAuthEndpoints();
    app.MapQuoteEndpoints();
    app.MapCollectionEndpoints();
}

app.Run();

public partial class Program { }
