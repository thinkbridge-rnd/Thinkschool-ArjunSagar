using System.Text.Json;
using QuotesApi.Models;

namespace QuotesApi.Outbox;

/// <summary>An event that still has to be, or already was, published. Saved in the same transaction as the change it describes.</summary>
public class OutboxMessage
{
    /// <summary>Generated once and stored, then sent as the Service Bus MessageId on every attempt: the consumers' idempotency key.</summary>
    public Guid EventId { get; private set; }

    public string Payload { get; private set; } = null!;

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Null until Service Bus has accepted the event.</summary>
    public DateTime? SentAtUtc { get; private set; }

    private OutboxMessage() { }

    /// <summary>The quote must already have its database-generated id.</summary>
    public static OutboxMessage ForQuote(Quote quote, DateTimeOffset now) => new()
    {
        EventId = Guid.NewGuid(),
        Payload = JsonSerializer.Serialize(new QuotePublished(quote.Id, quote.Author, quote.Text)),
        CreatedAtUtc = now.UtcDateTime,
    };
}

/// <summary>The JSON contract that the QuotesMessaging consumer reads.</summary>
public sealed record QuotePublished(int QuoteId, string Author, string Text);
