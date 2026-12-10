using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Quotes.Tests.Integration;

public sealed record CapturedLog(LogLevel Level, string Message, Dictionary<string, object?> State);

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<CapturedLog> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

    public void Dispose() { }

    private sealed class CapturingLogger(ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                foreach (var p in pairs) values[p.Key] = p.Value;
            entries.Enqueue(new CapturedLog(logLevel, formatter(state, exception), values));
        }
    }
}
