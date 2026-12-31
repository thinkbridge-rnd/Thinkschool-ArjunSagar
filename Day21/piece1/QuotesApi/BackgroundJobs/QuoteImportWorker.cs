namespace QuotesApi.BackgroundJobs;

/// <summary>Processes queued imports one at a time, outside any HTTP request.</summary>
public sealed class QuoteImportWorker(
    QuoteImportQueue queue,
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    ILogger<QuoteImportWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Also stop on ApplicationStopping, so we never wait for other hosted services to stop first.
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        var ct = stopping.Token;

        try
        {
            while (await queue.WaitForJobAsync(ct))
            {
                ct.ThrowIfCancellationRequested(); // before dequeuing: waiting jobs stay in the queue

                if (queue.TryDequeue(out var job))
                    await ProcessAsync(job, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task ProcessAsync(QuoteImportJob job, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested(); // before starting

            await using var scope = scopes.CreateAsyncScope(); // a new DbContext for every job
            await scope.ServiceProvider.GetRequiredService<IQuoteImporter>().ImportAsync(job, ct);

            logger.LogInformation("Import job {JobId} completed: {QuoteCount} quotes saved", job.Id, job.Quotes.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            logger.LogWarning("Import job {JobId} interrupted by shutdown before completion was confirmed", job.Id);
            throw;
        }
        catch (Exception ex)
        {
            // One bad job must not end the loop: an exception escaping ExecuteAsync stops the whole host by default.
            logger.LogError(ex, "Import job {JobId} failed", job.Id);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        queue.Close();
        await base.StopAsync(cancellationToken); // cancels stoppingToken, then waits for ExecuteAsync or the host's timeout

        // The base method returns normally on timeout too. Cancellation is cooperative: code that ignores it keeps running.
        if (ExecuteTask is { IsCompleted: false })
        {
            logger.LogWarning("Quote import worker did not stop before the shutdown timeout: a job is still running and any waiting jobs will be lost");
            return;
        }

        while (queue.TryDequeue(out var job))
            logger.LogWarning("Import job {JobId} abandoned by shutdown: it was never started", job.Id);

        logger.LogInformation("Quote import worker stopped");
    }
}
