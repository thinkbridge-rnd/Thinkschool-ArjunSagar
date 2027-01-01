using Azure.Messaging.ServiceBus;

namespace QuotesMessaging;

/// <summary>Peeks a subscription's real dead-letter queue. Peeking neither locks nor removes messages.</summary>
public sealed class DeadLetterReader(ServiceBusClient client)
{
    public async Task PrintAsync(string subscription, TextWriter output, CancellationToken ct)
    {
        await using var receiver = client.CreateReceiver(Topology.Topic, subscription,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });

        await output.WriteLineAsync($"DLQ {receiver.EntityPath}");
        foreach (var m in await receiver.PeekMessagesAsync(maxMessages: 50, cancellationToken: ct))
        {
            await output.WriteLineAsync($"""
                  MessageId:        {m.MessageId}
                  SequenceNumber:   {m.SequenceNumber}
                  DeliveryCount:    {m.DeliveryCount}
                  DeadLetterReason: {m.DeadLetterReason}
                  Description:      {m.DeadLetterErrorDescription}
                  EnqueuedTimeUtc:  {m.EnqueuedTime.UtcDateTime:O}
                  Body:             {m.Body}
                """);
        }
    }
}
