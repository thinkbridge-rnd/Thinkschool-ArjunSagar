using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace QuotesMessaging;

/// <summary>
/// One consumer of one subscription. Processes started with the same subscription compete: the broker locks each
/// message for one of them. A plain IHostedService, because ServiceBusProcessor already runs its own receive loop.
/// </summary>
public sealed class QuoteEventWorker(
    ServiceBusClient client,
    QuoteEventStore store,
    QuoteEventHandler handler,
    WorkerOptions options,
    ILogger<QuoteEventWorker> logger) : IHostedService, IAsyncDisposable
{
    private readonly ServiceBusProcessor _processor = client.CreateProcessor(Topology.Topic, options.Subscription,
        new ServiceBusProcessorOptions
        {
            ReceiveMode = ServiceBusReceiveMode.PeekLock,
            AutoCompleteMessages = false, // the handler settles, after its commit
            MaxConcurrentCalls = 1,
            PrefetchCount = 0,            // do not hold messages another worker could take
            MaxAutoLockRenewalDuration = TimeSpan.FromMinutes(2),
        });

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await store.InitializeAsync(cancellationToken);

        _processor.ProcessMessageAsync += handler.HandleAsync;
        _processor.ProcessErrorAsync += args =>
        {
            logger.LogError(args.Exception, "[{Worker}] Service Bus error during {Source}", options.Name, args.ErrorSource);
            return Task.CompletedTask;
        };

        await _processor.StartProcessingAsync(cancellationToken);
        logger.LogInformation("[{Worker}/{Subscription}] STARTED pid={Pid}", options.Name, options.Subscription, Environment.ProcessId);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("[{Worker}] STOPPING", options.Name);
        try
        {
            // Stops receiving, cancels args.CancellationToken and waits for the running handler to settle its message.
            // WaitAsync limits that wait to the host's shutdown timeout.
            await _processor.StopProcessingAsync(CancellationToken.None).WaitAsync(cancellationToken);
            logger.LogInformation("[{Worker}] STOPPED cleanly", options.Name);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("[{Worker}] Shutdown timeout: a handler is still running. Its message will be redelivered unless it was completed", options.Name);
        }
    }

    public ValueTask DisposeAsync() => _processor.DisposeAsync();
}
