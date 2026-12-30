# Verification log: background quote import

Baseline: commit `38e99b3`, an exact copy of `Day17/piece1` at `72aea33` (519 files; the Git tree hash `5467fb3` matches, which covers paths, modes and contents).

## Automated tests before the independent review (28 December 2026, local, SQLite)

| Run | Result |
|---|---|
| New unit tests: capacity, FIFO, scope per job, failure isolation, idle and active cancellation, admission closed on shutdown, concurrent enqueue and shutdown | 8 passed |
| New API tests: 202 while the job runs, persistence and ownership, rollback of a failed batch, 503 when full or closed, 400, 401, 403 | 10 passed |
| Full backend regression, run once | unit 157 passed; integration 283 passed, 6 skipped |

The 6 skipped tests need SQL Server, so the import has not been run against SQL Server. The Angular and gateway suites were not run. No workflow in this repository runs the Day 18 tests.

## Finding from the independent review: false "stopped" report

- **Defect:** when a job ignored cancellation past the shutdown timeout, `StopAsync` still logged "Quote import worker stopped" and drained the queue, although the worker was running.
- **Cause:** `BackgroundService.StopAsync` returns normally in both cases, when the worker ends and when the timeout expires. The code treated every return as success.
- **Impact:** a misleading log, and two readers on the queue. No job was run twice, because the worker checks cancellation before it dequeues.
- **Correction:** after the base call, `StopAsync` checks `ExecuteTask`. If it has not completed, it logs a timeout warning and returns without touching the queue. It never waits longer than the host's timeout.
- **Remaining limit:** cancellation is cooperative. It cannot forcibly end code that ignores the token; that work runs until it finishes or the process exits. On a timeout the waiting jobs are lost without their ids being logged.

| Targeted rerun: worker unit tests only | Result |
|---|---|
| New regression test, before the fix | failed: the log held "abandoned" and "worker stopped" while the job was still running (8 passed, 1 failed) |
| Same tests, after the fix | 9 passed |

The full suite and the API tests were **not** rerun after this fix. Their results above are from before it.

## Real API demonstration

`demo.sh` runs the published API as a normal process with a temporary SQLite file and a simulated 3 s of work per job. Final run, after the fix: `demo-output.txt`. The run before the review is kept in `demo-output-before-review.txt`.

The script now refuses a busy port, gives the API only its own settings (`env -i`, SQLite, Azure off), checks that its own process is alive and healthy, and waits for that process before deleting the temporary folder. Checked: a busy port and an API that dies at start each end with exit code 1 and a clear message. The final run was started with conflicting variables (`Production`, SQL Server, Azure on) and was not affected.

| Observed | Evidence |
|---|---|
| The response did not wait | 202 in 0.022 s; the job completed about 3 s later |
| The work was done | `GET /api/quotes` went from 12 quotes to 14 |
| SIGTERM with one job running and one waiting | process ended in about 0.03 s with exit code 0; the running job was logged as interrupted, the waiting one as abandoned; no rows from either |

## Shutdown semantics

1. `ApplicationStopping` closes the queue and cancels the worker. This does not depend on which hosted service stops first. `StopAsync` does the same again, for the case where only it is called.
2. Closing and enqueuing are atomic in the channel: a job is either accepted before the close or refused with 503. Once the server stops listening, clients get a connection error instead.
3. An idle worker wakes and exits. A running job receives the token in every asynchronous call.
4. Cancellation is checked before dequeuing and again before starting a job.
5. Once the worker has ended, jobs still waiting are logged as abandoned, with their ids. They are not processed.
6. If the worker has not ended when the host's timeout expires, that is logged as a timeout and the queue is left alone.

Cancellation does not undo a committed transaction. If shutdown arrives while the database is committing, the batch may already be saved, so the log says "before completion was confirmed", not "rolled back". Check the data before sending that batch again.

## Limitations

- The queue is in memory and is **not a durable job processor**. Accepted jobs can be lost on shutdown, restart or crash. After a crash there is not even an "abandoned" log line.
- No retries, no job status for the caller, and no duplicate detection.
- Each app instance has its own queue. With the Day 17 setting `minReplicas: 0`, scaling to zero can stop a worker that still has jobs.
- The Day 17 gateway does not forward this route. Nothing from Day 18 is deployed.
