using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Events;

namespace Quotes.Tests.Integration;

/// <summary>One captured log event: the rendered message plus every structured property (TraceId, QuoteId, ...). ActivityTraceId is Serilog's top-level W3C TraceId, the OpenTelemetry trace id.</summary>
public sealed record CapturedLog(LogLevel Level, string Message, Dictionary<string, object?> State, string? ActivityTraceId = null)
{
    public string? TraceId => State.TryGetValue("TraceId", out var id) ? id as string : null;
}

/// <summary>
/// Collects what the application logs. The application uses Serilog, which replaces the logging providers, so a
/// plain ILoggerProvider would never be called. Registered as an <see cref="ILogEventSink"/> in DI, which the
/// application's Serilog setup (ReadFrom.Services) picks up automatically. Scalar property values keep their .NET type.
/// </summary>
public sealed class CapturingLogSink : ILogEventSink
{
    public ConcurrentQueue<CapturedLog> Entries { get; } = new();

    public void Emit(LogEvent logEvent)
    {
        var state = new Dictionary<string, object?> { ["{OriginalFormat}"] = logEvent.MessageTemplate.Text };
        foreach (var (name, value) in logEvent.Properties)
            state[name] = value is ScalarValue scalar ? scalar.Value : value.ToString();

        Entries.Enqueue(new CapturedLog(ToLevel(logEvent.Level), logEvent.RenderMessage(), state, logEvent.TraceId?.ToString()));
    }

    private static LogLevel ToLevel(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => LogLevel.Trace,
        LogEventLevel.Debug => LogLevel.Debug,
        LogEventLevel.Information => LogLevel.Information,
        LogEventLevel.Warning => LogLevel.Warning,
        LogEventLevel.Error => LogLevel.Error,
        _ => LogLevel.Critical,
    };
}
