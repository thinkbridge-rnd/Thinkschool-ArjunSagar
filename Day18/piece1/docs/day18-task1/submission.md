# Submission: Day 18, Background jobs

**GitHub:** https://github.com/thinkbridge-rnd/Thinkschool-ArjunSagar/tree/main/Day18/piece1 (works once this is merged to `main`)

`POST /api/quotes/import` validates 1 to 100 quotes, puts one job on a bounded `Channel<T>` and returns 202. This worker saves the batch later.

## The BackgroundService

```csharp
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
```

## How it shuts down cleanly

On SIGTERM or Ctrl+C the host signals `ApplicationStopping`. The queue stops accepting jobs (new requests get 503) and the worker's token is cancelled. An idle worker wakes and exits. A running job is cancelled through the same token, which is passed to every async call, and no further job is started. `StopAsync` waits for the loop to end, up to the host's timeout. If the loop ended, it logs the id of every job that never started and reports the worker as stopped. If not, it logs a timeout and leaves the queue alone, because cancellation is cooperative and cannot force code that ignores the token to end. Cancellation does not undo a batch that was already committed, and waiting jobs are lost because the queue is only in memory.

Observed: with one job running and one waiting, the process exited with code 0 about 0.03 s after SIGTERM, and neither batch was saved.

**Found in review and fixed:** `BackgroundService.StopAsync` returns normally even when the timeout expires, so my first version logged "stopped" while a job was still running. It now checks `ExecuteTask`. A regression test failed before the fix and passes after it.

## Verification

- Before the review fix: full backend suite, 157 unit and 283 integration tests passed, 6 skipped (they need SQL Server).
- After the fix, targeted rerun: 9 of 9 worker tests passed. The full suite was not rerun.
- Final live demo: 202 in 0.022 s while the job took 3 s; quotes went from 12 to 14; clean exit on SIGTERM.

## Compared with IHostedService and Hangfire

`IHostedService` is only `StartAsync` and `StopAsync`: you start, track and cancel the work yourself, which suits short start and stop tasks. `BackgroundService` implements it for one long-running loop and supplies the stopping token. Either can run a simple timer (for example `PeriodicTimer`), but neither remembers schedules or jobs after a restart.

**When Hangfire over a hosted service?** When jobs must survive restarts or need persistent schedules, automatic retries or a dashboard.

## What did you learn this session?

Returning 202 is the easy part. The real design work is deciding what happens to accepted jobs when the queue is full, a job fails or the app stops.

## What would break this?

A crash or scale-to-zero after the 202 loses the job, because the queue exists only in memory. Sending the same batch twice also creates duplicate quotes.
