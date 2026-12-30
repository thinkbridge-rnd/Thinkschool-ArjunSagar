using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging.Abstractions;

namespace QuotesMessaging.Tests;

/// <summary>The real handler and database with a fake receiver that records how each message was settled.</summary>
public sealed class QuoteEventHandlerTests : IDisposable
{
    private readonly TempStore _db = new();
    private readonly FakeReceiver _receiver = new();

    public void Dispose() => _db.Dispose();

    private Task HandleAsync(QuotePublished e, int workMs = 0, CancellationToken ct = default, string? messageId = null)
    {
        var handler = new QuoteEventHandler(_db.Store, new WorkerOptions("test", Topology.AuthorStats, workMs),
            NullLogger<QuoteEventHandler>.Instance);
        var message = ServiceBusModelFactory.ServiceBusReceivedMessage(BinaryData.FromObjectAsJson(e), messageId: messageId ?? e.MessageId);
        return handler.HandleAsync(new ProcessMessageEventArgs(message, _receiver, ct));
    }

    [Fact]
    public async Task Success_IsCompletedOnlyAfterTheCommit()
    {
        string? totalWhenCompleted = null;
        _receiver.OnComplete = () => totalWhenCompleted = _db.AuthorTotal; // read on another connection: committed data only

        await HandleAsync(new(1, "Ada", "Text"));

        Assert.Equal(["complete"], _receiver.Settlements);
        Assert.Equal("1", totalWhenCompleted);
    }

    [Fact]
    public async Task Deduplication_UsesTheBrokerMessageId_NotTheQuoteId()
    {
        var (first, second) = ($"{Guid.NewGuid()}", $"{Guid.NewGuid()}"); // outbox event ids

        await HandleAsync(new(1, "Ada", "Text"), messageId: first);
        await HandleAsync(new(1, "Ada", "Text"), messageId: first);  // the relay published the same event twice
        Assert.Equal("1", _db.AuthorTotal);

        await HandleAsync(new(1, "Ada", "Text"), messageId: second); // another event, although the QuoteId is the same
        Assert.Equal("2", _db.AuthorTotal);
    }

    [Fact]
    public async Task Failure_IsAbandoned_AndNothingIsSaved()
    {
        await HandleAsync(new(1, "", "Text"));

        Assert.Equal(["abandon"], _receiver.Settlements);
        Assert.Equal("0", _db.ProcessedRows);
    }

    [Fact]
    public async Task Shutdown_AbandonsWithASeparateBoundedToken()
    {
        using var shutdown = new CancellationTokenSource();
        var handling = HandleAsync(new(1, "Ada", "Text"), workMs: 60_000, shutdown.Token);

        await shutdown.CancelAsync();
        await handling.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(["abandon"], _receiver.Settlements);
        Assert.Equal("0", _db.ProcessedRows);
        Assert.False(_receiver.TokenWasCancelled);
        Assert.True(_receiver.TokenCanBeCancelled);
    }

    [Fact]
    public async Task LockLostAfterTheCommit_IsNotAbandoned_AndTheRedeliveryIsADuplicate()
    {
        _receiver.OnComplete = () => throw new ServiceBusException("lost", ServiceBusFailureReason.MessageLockLost);
        await HandleAsync(new(1, "Ada", "Text"));

        _receiver.OnComplete = null;
        await HandleAsync(new(1, "Ada", "Text"));

        Assert.Equal(["complete", "complete"], _receiver.Settlements);
        Assert.Equal("1", _db.AuthorTotal);
    }

    private sealed class FakeReceiver : ServiceBusReceiver
    {
        public List<string> Settlements { get; } = [];
        public Action? OnComplete { get; set; }
        public bool TokenWasCancelled { get; private set; }
        public bool TokenCanBeCancelled { get; private set; }

        public override Task CompleteMessageAsync(ServiceBusReceivedMessage message, CancellationToken cancellationToken = default)
        {
            Record("complete", cancellationToken);
            OnComplete?.Invoke();
            return Task.CompletedTask;
        }

        public override Task AbandonMessageAsync(ServiceBusReceivedMessage message,
            IDictionary<string, object>? propertiesToModify = null, CancellationToken cancellationToken = default)
        {
            Record("abandon", cancellationToken);
            return Task.CompletedTask;
        }

        private void Record(string settlement, CancellationToken ct)
        {
            Settlements.Add(settlement);
            TokenWasCancelled = ct.IsCancellationRequested;
            TokenCanBeCancelled = ct.CanBeCanceled;
        }
    }
}
