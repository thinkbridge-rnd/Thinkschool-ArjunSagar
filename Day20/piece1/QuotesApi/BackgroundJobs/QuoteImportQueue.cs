using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using QuotesApi.Models;

namespace QuotesApi.BackgroundJobs;

/// <summary>
/// One batch, already validated and owned. The quotes are plain objects created for this job alone: nothing here
/// refers to the HttpContext, the request's cancellation token, its scoped services or its DbContext.
/// </summary>
public sealed record QuoteImportJob(Guid Id, IReadOnlyList<Quote> Quotes);

/// <summary>
/// Bounded, thread-safe, in-memory FIFO queue shared by the requests (writers) and the worker (reader).
/// Not durable: waiting jobs are lost when the process ends.
/// </summary>
public sealed class QuoteImportQueue
{
    private readonly Channel<QuoteImportJob> _channel;

    public QuoteImportQueue(IOptions<QuoteImportOptions> options, IHostApplicationLifetime lifetime)
    {
        // Wait makes TryWrite return false when full. The Drop modes would return true and lose a job silently.
        _channel = Channel.CreateBounded<QuoteImportJob>(new BoundedChannelOptions(options.Value.QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
        });

        // Admission ends as soon as shutdown begins, whichever hosted service is stopped first.
        lifetime.ApplicationStopping.Register(Close);
    }

    /// <summary>Never waits. False when the queue is full or closed. The channel makes this atomic with <see cref="Close"/>.</summary>
    public bool TryEnqueue(QuoteImportJob job) => _channel.Writer.TryWrite(job);

    /// <summary>Waits for a job without taking it. False when the queue is closed and empty.</summary>
    public ValueTask<bool> WaitForJobAsync(CancellationToken ct) => _channel.Reader.WaitToReadAsync(ct);

    public bool TryDequeue([NotNullWhen(true)] out QuoteImportJob? job) => _channel.Reader.TryRead(out job);

    /// <summary>Rejects new jobs from now on. Safe to call more than once; waiting jobs stay readable.</summary>
    public void Close() => _channel.Writer.TryComplete();
}
