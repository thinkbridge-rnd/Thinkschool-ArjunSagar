using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;

namespace QuotesMessaging;

public sealed record WorkerOptions(string Name, string Subscription, int SimulatedWorkMs);

/// <summary>Handles one PeekLock delivery: process, commit, then settle explicitly.</summary>
public sealed class QuoteEventHandler(QuoteEventStore store, WorkerOptions options, ILogger<QuoteEventHandler> logger)
{
    private static readonly TimeSpan SettlementTimeout = TimeSpan.FromSeconds(5);

    public async Task HandleAsync(ProcessMessageEventArgs args)
    {
        var message = args.Message;
        Log(LogLevel.Information, "RECEIVED", message);

        ProcessResult result;
        try
        {
            var e = message.Body.ToObjectFromJson<QuotePublished>()
                ?? throw new InvalidQuoteEventException("The message body is empty.");

            if (options.SimulatedWorkMs > 0)
                await Task.Delay(options.SimulatedWorkMs, args.CancellationToken);

            result = await store.ProcessAsync(options.Subscription, message.MessageId, options.Name, e, args.CancellationToken);
        }
        catch (OperationCanceledException) when (args.CancellationToken.IsCancellationRequested)
        {
            // Nothing was committed. Give the message back now instead of making others wait for the lock to expire.
            Log(LogLevel.Warning, "INTERRUPTED by shutdown, nothing saved", message);
            await SettleAsync("ABANDONED", message, ct => args.AbandonMessageAsync(message, cancellationToken: ct));
            return;
        }
        catch (Exception ex)
        {
            // Abandon, and let the broker dead-letter it once MaxDeliveryCount is reached. This demo does so for every
            // failure. In production a known permanent one (InvalidQuoteEventException, JsonException) would go straight
            // to args.DeadLetterMessageAsync, because retrying cannot help.
            Log(LogLevel.Error, $"FAILED ({ex.GetType().Name}: {ex.Message})", message);
            await SettleAsync("ABANDONED", message, ct => args.AbandonMessageAsync(message, cancellationToken: ct));
            return;
        }

        // Only reached after the commit (or for a message committed earlier).
        Log(LogLevel.Information, result == ProcessResult.Applied ? "APPLIED" : "DUPLICATE, no business change", message);
        await SettleAsync("COMPLETED", message, ct => args.CompleteMessageAsync(message, ct));
    }

    private async Task SettleAsync(string outcome, ServiceBusReceivedMessage message, Func<CancellationToken, Task> settle)
    {
        // Own token: during shutdown args.CancellationToken is already cancelled, and None could wait too long.
        using var timeout = new CancellationTokenSource(SettlementTimeout);
        try
        {
            await settle(timeout.Token);
            Log(LogLevel.Information, outcome, message);
        }
        catch (ServiceBusException ex) when (ex.Reason == ServiceBusFailureReason.MessageLockLost)
        {
            // The broker will deliver it again. If it was committed, the retry is recognised as a duplicate.
            Log(LogLevel.Warning, $"LOCK LOST, not {outcome}; it will be redelivered", message);
        }
        catch (Exception ex)
        {
            // Same consequence: the lock expires and the message is redelivered.
            Log(LogLevel.Warning, $"SETTLEMENT FAILED ({ex.GetType().Name}), not confirmed as {outcome}", message);
        }
    }

    private void Log(LogLevel level, string what, ServiceBusReceivedMessage m) =>
        logger.Log(level, "[{Worker}/{Subscription}] {What} MessageId={MessageId} Seq={SequenceNumber} Delivery={DeliveryCount}",
            options.Name, options.Subscription, what, m.MessageId, m.SequenceNumber, m.DeliveryCount);
}
