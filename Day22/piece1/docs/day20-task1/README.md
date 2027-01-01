# Day 20 Task 1: transactional outbox

`POST /api/quotes` saves the quote and an `OutboxMessages` row in one EF Core transaction. `OutboxRelay`, a BackgroundService, publishes pending rows to Azure Service Bus and then sets `SentAtUtc`. The Day 19 consumer in `QuotesMessaging` deduplicates by the broker's MessageId, which is the stored `EventId`.

```
POST /api/quotes -> [ INSERT quote, INSERT outbox row ] COMMIT -> 201
OutboxRelay      -> read pending -> publish -> set SentAtUtc
QuotesMessaging  -> [ INSERT ProcessedMessages, update AuthorStats ] COMMIT -> complete the message
```

## Settings

The relay is off by default; rows are written either way and wait. To run it, set `Outbox__Enabled=true` and `Outbox__Namespace=<name>.servicebus.windows.net`. Access uses `Azure__Credential` (`AzureCli` or `ManagedIdentity`), never a key. `Outbox__DemoPauseAt` is refused at startup outside Development.

## Crash demo

`docs/day20-task1/crash-demo.sh` kills the API with `kill -9` before publishing (A) and after publishing but before marking sent (B), then restarts it on the same database.

| | A | B |
|---|---|---|
| Row after the crash | pending | pending |
| Messages with that MessageId | 1 | 2 (Seq 2 and 3) |
| Consumer | 1 APPLIED | 1 APPLIED, 1 DUPLICATE |
| Author's quote count | 1 | 1 |

Output: [demo-output.txt](evidence/demo-output.txt). API logs, consumer logs, test results and the Azure state are in [evidence](evidence). Relay log times are local (UTC+05:30); all others are UTC.

### Screenshots

Both show the saved output of the live run, printed from `evidence/demo-output.txt`.

**I_1: crash before publishing and successful recovery.** The event is pending after `kill -9`. After the restart it is published once, marked sent and applied once.

![Crash before publishing and recovery](screenshots/I_1.png)

**I_2: crash after publishing, duplicate detection and final database state.** Two messages have the same MessageId (Seq 2 and 3): one is APPLIED, the other is a DUPLICATE. Each author's quote count is 1.

![Crash after publishing, duplicate detection and final state](screenshots/I_2.png)

## Limits

- Delivery is at least once: a message can be sent twice, and the consumer applies it once.
- Out of scope: `POST /api/quotes/import` and demo seeding save quotes without an outbox event.
- Several relays can publish the same event twice. That is safe, but wasteful. Order is not guaranteed.
- An event that always fails stays pending and is retried on every pass; there is no alert. During an outage, each pending event makes up to 3 tries per pass.
- Sent rows and consumer deduplication records are never cleaned up. Removing a deduplication record too early would allow a repeated effect.
- If EF Core connection retries are enabled for SQL Server later, the transaction in `QuoteRepository` must run inside an execution strategy.
