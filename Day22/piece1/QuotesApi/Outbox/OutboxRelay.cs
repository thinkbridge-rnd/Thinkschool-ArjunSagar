using Azure.Messaging.ServiceBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using QuotesApi.Data;
using QuotesApi.Services;

namespace QuotesApi.Outbox;

/// <summary>
/// Publishes pending outbox events and marks each one sent only after Service Bus has accepted it. A crash between the two
/// steps leaves the event pending, so it is published again with the same MessageId (at-least-once delivery).
/// </summary>
public sealed class OutboxRelay(
    IServiceScopeFactory scopes,
    ServiceBusSender sender,
    IClock clock,
    IOptions<OutboxOptions> options,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    private static readonly TimeSpan MarkSentTimeout = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Outbox relay started, pid {Pid}", Environment.ProcessId);

        try
        {
            while (true)
            {
                try
                {
                    await PublishPendingAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Outbox polling failed; trying again in {PollSeconds} s", options.Value.PollSeconds);
                }

                await Task.Delay(TimeSpan.FromSeconds(options.Value.PollSeconds), stoppingToken);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            logger.LogInformation("Outbox relay stopped");
        }
    }

    /// <summary>
    /// One pass: tries every event that is pending now once, oldest first. A failed event stays pending for the next pass and
    /// does not stop the ones after it.
    /// </summary>
    internal async Task PublishPendingAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        // Only the ids, and no row limit: with one, enough failing old events would hide the newer ones forever.
        var pending = await db.OutboxMessages
            .Where(m => m.SentAtUtc == null)
            .OrderBy(m => m.CreatedAtUtc)
            .Select(m => m.EventId)
            .ToListAsync(ct);

        foreach (var eventId in pending)
        {
            try
            {
                await PublishAsync(db, eventId, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Outbox event {EventId} was not confirmed as sent; it stays pending", eventId);
            }
        }
    }

    private async Task PublishAsync(QuotesDbContext db, Guid eventId, CancellationToken ct)
    {
        // No transaction is open here or during the network call below.
        var payload = await db.OutboxMessages
            .Where(m => m.EventId == eventId && m.SentAtUtc == null)
            .Select(m => m.Payload)
            .SingleOrDefaultAsync(ct);

        if (payload is null)
            return; // another relay has sent it since the pass began

        await PauseForDemoAsync(OutboxPausePoint.BeforePublish, eventId, ct);

        // Returns once the broker has accepted the message. The client makes a limited number of retries (see AddOutbox).
        await sender.SendMessageAsync(new ServiceBusMessage(payload)
        {
            MessageId = eventId.ToString(),
            Subject = nameof(QuotePublished),
            ContentType = "application/json",
        }, ct);
        logger.LogInformation("Outbox event {EventId} published", eventId);

        await PauseForDemoAsync(OutboxPausePoint.AfterPublish, eventId, ct);

        // Own token: a shutdown that starts now should not turn a published event into an avoidable duplicate.
        using var timeout = new CancellationTokenSource(MarkSentTimeout);
        var sentAt = clock.UtcNow.UtcDateTime;
        await db.OutboxMessages
            .Where(m => m.EventId == eventId && m.SentAtUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.SentAtUtc, sentAt), timeout.Token);
        logger.LogInformation("Outbox event {EventId} marked sent", eventId);
    }

    private async Task PauseForDemoAsync(OutboxPausePoint point, Guid eventId, CancellationToken ct)
    {
        if (options.Value.DemoPauseAt != point)
            return;

        logger.LogWarning("DEMO PAUSE {PausePoint} for outbox event {EventId}, pid {Pid}", point, eventId, Environment.ProcessId);
        await Task.Delay(Timeout.Infinite, ct);
    }
}
