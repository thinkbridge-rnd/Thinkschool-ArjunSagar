using System.Diagnostics;

namespace QuotesApi;

/// <summary>The application's own ActivitySource. Registered with OpenTelemetry via AddSource(<see cref="SourceName"/>).</summary>
public static class Telemetry
{
    public const string SourceName = "QuotesApi";

    public static readonly ActivitySource Source = new(SourceName);
}
