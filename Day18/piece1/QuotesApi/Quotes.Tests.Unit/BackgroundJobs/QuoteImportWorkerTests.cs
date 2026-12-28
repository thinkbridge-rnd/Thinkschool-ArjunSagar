using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuotesApi.BackgroundJobs;
using QuotesApi.Models;

namespace Quotes.Tests.Unit.BackgroundJobs;

/// <summary>The real queue and worker with a scripted importer. Tests wait on signals; the timeout only stops a broken test from hanging.</summary>
public sealed class QuoteImportWorkerTests : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly ApplicationLifetime _lifetime = new(NullLogger<ApplicationLifetime>.Instance);
    private readonly Script _script = new();
    private readonly LogList _logs = new();
    private readonly ServiceProvider _services;
    private readonly QuoteImportQueue _queue;
    private readonly QuoteImportWorker _worker;

    public QuoteImportWorkerTests()
    {
        _services = new ServiceCollection()
            .AddSingleton(_script)
            .AddScoped<IQuoteImporter, ScriptedImporter>()
            .BuildServiceProvider(validateScopes: true);
        _queue = new QuoteImportQueue(Options.Create(new QuoteImportOptions { QueueCapacity = 2 }), _lifetime);
        _worker = new QuoteImportWorker(_queue, _services.GetRequiredService<IServiceScopeFactory>(), _lifetime, _logs);
    }

    public async ValueTask DisposeAsync()
    {
        await _worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);
        _worker.Dispose();
        await _services.DisposeAsync();
    }

    [Fact]
    public void Queue_RejectsWhenFull_KeepsFifoOrder_AndAcceptsAgainAfterADequeue()
    {
        var (a, b, c) = (Job(), Job(), Job());

        _queue.TryEnqueue(a).Should().BeTrue();
        _queue.TryEnqueue(b).Should().BeTrue();
        _queue.TryEnqueue(c).Should().BeFalse("the capacity is 2");

        _queue.TryDequeue(out var first).Should().BeTrue();
        first.Should().BeSameAs(a);
        _queue.TryEnqueue(c).Should().BeTrue();
        _queue.TryDequeue(out var second);
        _queue.TryDequeue(out var third);
        new[] { second, third }.Should().Equal(b, c);
    }

    [Fact]
    public async Task Jobs_RunInOrder_EachInItsOwnScope()
    {
        var (a, b) = (Job(), Job());
        _queue.TryEnqueue(a);
        _queue.TryEnqueue(b);

        await _worker.StartAsync(CancellationToken.None);
        var first = await NextStartedAsync();
        first.Release.SetResult();
        var second = await NextStartedAsync();
        second.Release.SetResult();

        new[] { first.Job, second.Job }.Should().Equal(a, b);
        second.Importer.Should().NotBeSameAs(first.Importer);
    }

    [Fact]
    public async Task FailedJob_IsLogged_AndTheNextJobStillRuns()
    {
        var (bad, good) = (Job(), Job());
        _queue.TryEnqueue(bad);
        _queue.TryEnqueue(good);

        await _worker.StartAsync(CancellationToken.None);
        (await NextStartedAsync()).Release.SetException(new InvalidOperationException("boom"));
        var next = await NextStartedAsync();

        next.Job.Should().BeSameAs(good);
        _logs.Should().Contain(l => l.Level == LogLevel.Error && l.Message == $"Import job {bad.Id} failed");
        _worker.ExecuteTask!.IsCompleted.Should().BeFalse();
        next.Release.SetResult();
    }

    [Fact]
    public async Task IdleWorker_StopsCleanly()
    {
        await _worker.StartAsync(CancellationToken.None);

        await _worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        _worker.ExecuteTask!.IsFaulted.Should().BeFalse();
        _logs.Should().NotContain(l => l.Level >= LogLevel.Warning);
    }

    [Theory]
    [InlineData(true)]  // the host announces shutdown; this worker's StopAsync has not been called yet
    [InlineData(false)] // only StopAsync is called
    public async Task ActiveWorker_CancelsTheJob_AndDoesNotStartTheNext(bool viaApplicationStopping)
    {
        var (running, waiting) = (Job(), Job());
        _queue.TryEnqueue(running);
        _queue.TryEnqueue(waiting);
        await _worker.StartAsync(CancellationToken.None);
        await NextStartedAsync(); // never released: only cancellation can end it

        if (viaApplicationStopping)
        {
            _lifetime.StopApplication();
            await _worker.ExecuteTask!.WaitAsync(Timeout);
        }
        await _worker.StopAsync(CancellationToken.None).WaitAsync(Timeout);

        _script.Started.Reader.TryRead(out _).Should().BeFalse("the waiting job must not start");
        _logs.Where(l => l.Level == LogLevel.Warning).Select(l => l.Message).Should().Equal(
            $"Import job {running.Id} interrupted by shutdown before completion was confirmed",
            $"Import job {waiting.Id} abandoned by shutdown: it was never started");
    }

    [Fact]
    public async Task ShutdownTimeout_WhileAJobIgnoresCancellation_IsNotReportedAsStopped_AndLeavesTheQueueAlone()
    {
        _script.IgnoreCancellation = true;
        _queue.TryEnqueue(Job());
        _queue.TryEnqueue(Job());
        await _worker.StartAsync(CancellationToken.None);
        var running = await NextStartedAsync();

        try
        {
            using var timeout = new CancellationTokenSource(); // stands in for the host's shutdown timeout
            var stop = _worker.StopAsync(timeout.Token);
            stop.IsCompleted.Should().BeFalse("the job is still running and the timeout has not expired");

            timeout.Cancel();
            await stop.WaitAsync(Timeout); // returns although the job never ends

            _worker.ExecuteTask!.IsCompleted.Should().BeFalse();
            _logs.Should().ContainSingle().Which.Should().Be((LogLevel.Warning,
                "Quote import worker did not stop before the shutdown timeout: a job is still running and any waiting jobs will be lost"));
            _queue.WaitForJobAsync(CancellationToken.None).IsCompletedSuccessfully.Should().BeTrue("the waiting job was not drained");
        }
        finally
        {
            running.Release.SetResult();
        }

        await _worker.ExecuteTask!.WaitAsync(Timeout);
        _script.Started.Reader.TryRead(out _).Should().BeFalse("the waiting job must not start after shutdown");
    }

    [Fact]
    public void Shutdown_ClosesAdmission_BeforeAnyHostedServiceIsStopped()
    {
        _lifetime.StopApplication();

        _queue.TryEnqueue(Job()).Should().BeFalse();
    }

    [Fact]
    public async Task ConcurrentEnqueueAndShutdown_AccountsForEveryAcceptedJob()
    {
        // Not started, so every accepted job must be reported as abandoned: none lost silently, none accepted late.
        var queue = new QuoteImportQueue(Options.Create(new QuoteImportOptions { QueueCapacity = 1000 }), _lifetime);
        using var worker = new QuoteImportWorker(queue, _services.GetRequiredService<IServiceScopeFactory>(), _lifetime, _logs);
        var accepted = new ConcurrentBag<Guid>();
        using var ready = new Barrier(5);

        var writers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            ready.SignalAndWait();
            for (var i = 0; i < 200; i++)
            {
                var job = Job();
                if (queue.TryEnqueue(job)) accepted.Add(job.Id);
            }
        })).ToArray();
        ready.SignalAndWait();
        await worker.StopAsync(CancellationToken.None);
        await Task.WhenAll(writers);

        _logs.Where(l => l.Level == LogLevel.Warning).Select(l => l.Message).Should().BeEquivalentTo(
            accepted.Select(id => $"Import job {id} abandoned by shutdown: it was never started"));
        queue.TryDequeue(out _).Should().BeFalse();
    }

    private static QuoteImportJob Job() =>
        new(Guid.NewGuid(), [Quote.Create("Author", "Text", new QuoteOwner("issuer", "1")).Quote!]);

    private async Task<Started> NextStartedAsync() => await _script.Started.Reader.ReadAsync().AsTask().WaitAsync(Timeout);

    private sealed record Started(QuoteImportJob Job, IQuoteImporter Importer, TaskCompletionSource Release);

    private sealed class Script
    {
        public Channel<Started> Started { get; } = Channel.CreateUnbounded<Started>();
        public bool IgnoreCancellation { get; set; }
    }

    /// <summary>Announces each job, then waits until the test releases it, fails it or the worker cancels it.</summary>
    private sealed class ScriptedImporter(Script script) : IQuoteImporter
    {
        public Task ImportAsync(QuoteImportJob job, CancellationToken ct)
        {
            var started = new Started(job, this, new(TaskCreationOptions.RunContinuationsAsynchronously));
            script.Started.Writer.TryWrite(started);
            return script.IgnoreCancellation ? started.Release.Task : started.Release.Task.WaitAsync(ct);
        }
    }

    private sealed class LogList : ConcurrentQueue<(LogLevel Level, string Message)>, ILogger<QuoteImportWorker>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) =>
            Enqueue((level, format(state, ex)));
    }
}
