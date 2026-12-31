using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;

namespace QuotesMessaging;

public sealed class QuotePublisher(ServiceBusClient client, ILogger<QuotePublisher> logger)
{
    /// <summary>Sends every event to the topic; the broker copies each one to every subscription.</summary>
    public async Task PublishAsync(IReadOnlyCollection<QuotePublished> events, CancellationToken ct)
    {
        await using var sender = client.CreateSender(Topology.Topic);

        await sender.SendMessagesAsync(events.Select(ToMessage), ct);

        foreach (var e in events)
            logger.LogInformation("PUBLISHED MessageId={MessageId}", e.MessageId);
    }

    private static ServiceBusMessage ToMessage(QuotePublished e) => new(BinaryData.FromObjectAsJson(e))
    {
        MessageId = e.MessageId,
        Subject = nameof(QuotePublished),
        ContentType = "application/json",
    };
}
