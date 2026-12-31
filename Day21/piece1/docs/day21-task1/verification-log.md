# Day 21 Task 1: verification log

All checks ran on 2026-12-31 against the uncommitted implementation on top of baseline `a0e16fa`. The design and the summary of results are in [README.md](README.md); this file records how they were obtained and what they do not prove.

## Environment

| | |
|---|---|
| Machine | Apple M2, 8 cores, 16 GB, macOS 15.6.1; API, k6, SQL Server and Redis all on it |
| .NET | SDK 10.0.404, ASP.NET Core runtime 10.0.15 |
| Packages | Microsoft.Extensions.Caching.Hybrid 10.11.1, Microsoft.Extensions.Caching.StackExchangeRedis 10.0.16, which uses StackExchange.Redis 2.7.27 |
| Docker | Engine 29.10.1; `redis:7-alpine` (arm64); `mcr.microsoft.com/mssql/server:2022-latest` (amd64, **emulated**) |
| Tools | k6 2.4.0, dotnet-counters 11.0.756701 |

## Commands

Run from `Day21/piece1`. The test projects were built first, and the suites then ran in parallel.

```
dotnet test QuotesApi/Quotes.Tests.Integration --no-build
TEST_DB_PROVIDER=SqlServer dotnet test QuotesApi/Quotes.Tests.Integration --no-build
dotnet test QuotesApi/Quotes.Tests.Unit --no-build
dotnet test QuotesGateway/QuotesGateway.Tests --no-build
dotnet test QuotesMessaging/QuotesMessaging.Tests --no-build

cd QuotesApi && dotnet build -c Release
COUNTERS=<path>/dotnet-counters load/hybrid-cache/run-benchmark.sh <output-folder>
python3 ../docs/day21-task1/review-checks.py
```

## Tests

| Suite | Database | Passed | Skipped | Failed |
|---|---|---|---|---|
| Integration | SQLite | 295 | 6 (need SQL Server) | 0 |
| Integration | SQL Server 2022, Testcontainers | 304 | 0 | 0 |
| Unit | none | 158 | 0 | 0 |
| Gateway | in-process hosts | 24 | 0 | 0 |
| Messaging | SQLite | 9 | 0 | 0 |

The provider totals differ (301 and 304) because parameterized tests are counted differently when they are skipped as a whole.

Mutations: [mutation-results.txt](evidence/mutation-results.txt). Removing invalidation fails 2 of the 7 cache tests; giving every call its own key fails 4.

## Benchmark method

- Release build, environment `Testing`, log level Warning. The environment is not `Production` because that one requires gateway authentication settings; the first attempt stopped there before measuring anything.
- For every run: Redis flushed, a new API process, a 4 s warm-up on page 2, then 50 k6 users requesting page 1 back to back for 20 s. Order: off, on, on, off, off, on.
- Database queries: executions of the paged list query in `sys.dm_exec_query_stats`, with the plan cache cleared before each run.
- Queries per second = count / 20.
- Hit rate = (memory hits + Redis hits) / requests.

| Run | Requests | DB queries | Memory hits | Memory misses | Redis hits | Redis misses | Joins | Hit rate |
|---|---|---|---|---|---|---|---|---|
| 1 off | 124,099 | 124,099 | | | | | | |
| 2 on | 1,009,238 | 1 | 1,009,138 | 100 | 1 | 1 | 98 | 99.9902% |
| 3 on | 1,132,195 | 1 | 1,132,095 | 100 | 1 | 1 | 98 | 99.9913% |
| 4 off | 141,104 | 141,104 | | | | | | |
| 5 off | 140,321 | 140,321 | | | | | | |
| 6 on | 1,088,339 | 1 | 1,088,239 | 100 | 1 | 1 | 98 | 99.9909% |

The sources agree: with the cache off, SQL Server's count equals k6's requests. With it on, memory hits + misses equals k6's requests, and misses equals Redis hits + Redis misses + joins.

The 100 misses are two groups of 50. At the start, Redis was empty too: 1 query, 49 joins. When the memory copy expired 15 s later, Redis still had the page: 1 Redis hit, 49 joins, **no query**. Only the first group is a cold cache.

## Cold cache

Redis was flushed and the API restarted before the five rounds. Each round asks for a page that had never been requested (11 to 15), so it is absent from memory and from Redis. `cold-on.csv` shows the same step in every round:

| After round | Memory hits | Memory misses | Redis hits | Redis misses | DB queries | Joins |
|---|---|---|---|---|---|---|
| 1 | 0 | 100 | 0 | 1 | 1 | 99 |
| 2 | 0 | 200 | 0 | 2 | 2 | 198 |
| 3 | 0 | 300 | 0 | 3 | 3 | 297 |
| 4 | 0 | 400 | 0 | 4 | 4 | 396 |
| 5 | 0 | 500 | 0 | 5 | 5 | 495 |

99 joins and 0 memory hits per round mean that all 100 requests were waiting for the same load. SQL Server also counted 1 query per round, against 100 with the cache off.

The 50-caller test does not depend on timing. The database command is held open while all 50 calls are made, the test asserts that none has completed, and only then is the command released.

## Checks the benchmark does not cover

Script: [review-checks.py](review-checks.py). Output: [review-checks-output.txt](evidence/review-checks-output.txt). Real API processes and a real Redis, with SQLite.

- **Default settings:** the API starts and serves the list with no Redis configured or running.
- **Invalidation:** after a create, a delete and a completed import, the list was correct and the timestamp of the tag `quotes` in Redis had advanced. In the code, each call comes after the commit.
- **Second instance:** it kept the old list for 15 s when the first instance had already put the new page in Redis, and for 60 s when it had not.
- **Redis not answering:** the first uncached request took 0.87 to 1.52 s, and the following ones under 0.01 s.

The delay is expected, although it is longer than the configured 500 ms. The log shows why: `1494ms elapsed, timeout is 500ms`. The client checks for timeouts periodically rather than at the exact moment. After the timeout it treats the connection as down, and `BacklogPolicy.FailFast` makes later calls fail at once. The 1.19 s in the benchmark is in this range.

## Limits of this evidence

- **SQL Server ran under emulation**, and the load generator shared the CPU with everything else. Absolute latency and throughput, and the size of the p99 improvement, will differ elsewhere. The query counts do not depend on this.
- **Closed-loop load:** with the cache on, the same 50 users completed about 8 times as many requests. The p99 values compare equal concurrency, not equal request rates.
- **20 s runs do not reach the 60 s expiry.** Longer runs would add about one query per minute for each page in use.
- **One page and no writes.** The hit rate is a best case.
- With the cache off, the overlap of the 100 cold requests was not measured, only that they made 100 queries.
- In the no-coalescing mutation, the 50-caller test fails on "no caller has completed", before it reaches the query count.

Not verified:

- No test proves that the shared query needs its own DbContext. The cancellation test calls the cache service directly, without a request scope, so it would not catch use of the request's DbContext. That rests on code and HybridCache source review.
- A read overlapping a write can cache the old list again. This comes from the HybridCache 10.11.1 source and was not reproduced.
- Stampede protection across two instances: the claim of up to one query per instance was not measured.
- A managed Redis with TLS, the `Production` environment and any deployment.
