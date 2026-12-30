using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Outbox;

public enum OutboxPausePoint { None, BeforePublish, AfterPublish }

public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Runs the relay. When false, events are still saved and wait in the table.</summary>
    public bool Enabled { get; init; }

    /// <summary>For example my-namespace.servicebus.windows.net. Not a connection string: access is by identity.</summary>
    public string Namespace { get; init; } = "";

    public string Topic { get; init; } = "";

    [Range(1, 3600)]
    public int PollSeconds { get; init; } = 5;

    /// <summary>Development only: the relay stops at this point so that the process can be killed there.</summary>
    public OutboxPausePoint DemoPauseAt { get; init; }
}
