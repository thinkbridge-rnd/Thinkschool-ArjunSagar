namespace QuotesMessaging;

/// <summary>The event on the topic. Nullable strings: a message from outside can contain anything.</summary>
public sealed record QuotePublished(int QuoteId, string? Author, string? Text)
{
    /// <summary>
    /// The idempotency key of events that this tool publishes itself. It is derived from the business event, not a new GUID per
    /// send, so a publisher that retries or restarts sends the same id again and consumers can recognise it.
    /// Events from the QuotesApi outbox carry their stored EventId instead. Consumers read only the broker's MessageId.
    /// </summary>
    public string MessageId => $"quote-published-{QuoteId}";
}

public static class Topology
{
    public const string Topic = "quote-events-day20"; // separate from the Day 19 topic and its messages
    public const string AuthorStats = "author-stats";
    public const string QuoteAudit = "quote-audit";
    public static readonly string[] Subscriptions = [AuthorStats]; // the only one created on the Day 20 topic
}
