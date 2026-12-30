# Day 19 Task 1: Service Bus topic, competing consumers and dead-letter queue

> Day 20: this copy now uses the topic `quote-events-day20`, with only the `author-stats` subscription, and consumes events from the QuotesApi outbox. See [docs/day20-task1](../docs/day20-task1/README.md). The text below describes Day 19.

A standalone demo. `QuotesApi`, the gateway and the Angular app are unchanged and do not use it.

```
publisher -> topic quote-events
               |- author-stats -> stats-A and stats-B (separate processes, competing)
               |- quote-audit  -> audit-A
```

- **Settlement:** PeekLock, settled explicitly. A message is completed only after its database commit.
- **Idempotency:** the primary key `(Subscription, MessageId)` is written in the same SQLite transaction as the business change. Broker duplicate detection is off, so duplicates really reach the consumers.
- **Poison messages:** a failed message is abandoned, and the broker dead-letters it after 3 deliveries. In production, a known permanent failure (invalid data, unreadable JSON) would normally be dead-lettered immediately.

## Azure setup

Standard tier is required for topics (about USD 0.013 per hour). Sign-in is through `az login`; key access is disabled.

```bash
RG=rg-day19-servicebus; NS=<unique-name>
az provider register -n Microsoft.ServiceBus --wait
az group create -n $RG -l centralindia
az servicebus namespace create -g $RG -n $NS -l centralindia --sku Standard --disable-local-auth true --min-tls 1.2
ID=$(az servicebus namespace show -g $RG -n $NS --query id -o tsv)
ME=$(az ad signed-in-user show --query id -o tsv)
for ROLE in Sender Receiver; do
  az role assignment create --assignee-object-id $ME --assignee-principal-type User --role "Azure Service Bus Data $ROLE" --scope $ID
done
az servicebus topic create -g $RG --namespace-name $NS -n quote-events --enable-duplicate-detection false
for SUB in author-stats quote-audit; do
  az servicebus topic subscription create -g $RG --namespace-name $NS --topic-name quote-events -n $SUB --max-delivery-count 3 --lock-duration PT30S
done
```

The namespace used for the demo is kept for possible reuse, so it continues to cost about USD 0.32 per day.

## Demo

Run everything from this folder, so the workers share `quotes-messaging.db`. In every terminal:
`export ServiceBus__Namespace=$NS.servicebus.windows.net`

```bash
dotnet test QuotesMessaging.Tests        # no Azure needed
dotnet build

# three terminals
dotnet run --no-build -- worker --subscription author-stats --name stats-A
dotnet run --no-build -- worker --subscription author-stats --name stats-B
dotnet run --no-build -- worker --subscription quote-audit  --name audit-A

# a fourth terminal
dotnet run --no-build -- publish --start 1 --count 20              # both subscriptions get all 20
dotnet run --no-build -- publish-duplicate --start 101 --count 10  # each MessageId is sent twice
dotnet run --no-build -- publish-poison --start 901
dotnet run --no-build -- dlq
dotnet run --no-build -- counts
```

Shutdown: stop both stats workers and start stats-A with `--work-ms 10000`. Publish one event with `--start 201 --count 1`,
press Ctrl+C in stats-A after it logs RECEIVED, then start stats-B.

Processed ids are remembered. To repeat the demo use new `--start` values, or delete `quotes-messaging.db*`.

## Verification log (29 December 2026, real Azure Service Bus)

| Check | Observed |
|---|---|
| Automated tests | 8 of 8 passed |
| 20 distinct messages | quote-audit processed 20; author-stats processed 20, split 10 (stats-A) and 10 (stats-B) |
| 10 ids sent twice | 2 deliveries per id and subscription, with different sequence numbers: 1 APPLIED, 1 DUPLICATE. Totals rose by 10, not 20 |
| Concurrent duplicates | For all 10 ids, stats-A and stats-B held the two copies at the same time |
| Poison `quote-published-901` | 3 deliveries per subscription, then in both DLQs: DeliveryCount 3, `MaxDeliveryCountExceeded`. No data changed |
| SIGTERM during processing | stats-A saved nothing, abandoned the message and exited with code 0 in under 0.1 s. stats-B processed it as delivery 2 |

### Manual confirmation in the Azure Portal

On 29 December 2026 I checked the `author-stats` dead-letter queue in Service Bus Explorer. `quote-published-901` was there after three delivery attempts, with the reason `MaxDeliveryCountExceeded`.

- [I1: the message in the Dead-letter tab, with its body](docs/screenshots/I1.png) (top bar cropped to remove an email address)
- [I2: delivery count 3 and the dead-letter reason](docs/screenshots/I2.png)
- [I3: the remaining broker properties](docs/screenshots/I3.png)

The `quote-audit` dead-letter queue was checked with the `dlq` command: [dlq-after.txt](docs/evidence/dlq-after.txt).

### Evidence files

All in [docs/evidence](docs/evidence). The worker, publisher, DLQ and count files are unedited program output.

| Evidence | Files |
|---|---|
| Publisher | `publish.txt`, `publish-dup.txt`, `publish-poison.txt`, `shutdown-publish.txt` |
| Competing consumers | `stats-A.txt`, `stats-B.txt`, and `audit-A.txt` for the other subscription |
| Duplicates | `overlap.txt`, computed from the worker logs |
| DLQ, before and after the poison message | `dlq-before.txt`, `dlq-after.txt` |
| Database counts | `counts-1.txt` (distinct), `counts-2.txt` (duplicates), `counts-3.txt` (poison), `counts-final.txt` |
| Shutdown | `shutdown-A.txt`, `shutdown-B.txt`, `shutdown-audit.txt`; `shutdown-console.txt` has the exit codes, copied from the terminal |
| Tests and Azure settings | `test-results.txt`, `azure-configuration.txt` |

### Not tested live

Tested only by the automated tests, not live: a lock lost after the commit, and a database lock held longer than SQLite's own timeout.

## Known limitations

- SQLite works here because all workers run on one machine. Workers on several machines need a shared database server.
- Nothing links saving a quote to publishing its event. A real integration needs a transactional outbox.
- Abandoned messages are retried at once, so an outage of a few seconds can use up all 3 deliveries. A shutdown during processing also uses one.
- A different event sent with an already used MessageId is ignored as a duplicate.
- `ProcessedMessages` is never cleaned up, and nothing replays the DLQ.
