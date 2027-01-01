# Day 21 Task 1: HybridCache with stampede protection

`GET /api/quotes` is the application's main list: public, identical for every caller, and read far more often than it changes. Its pages are cached in memory (15 s) and in Redis (60 s).

```
GET /api/quotes?page=1&size=10
  -> validate -> memory -> Redis -> one shared database query -> fill both levels
POST, DELETE and import -> commit -> clear the tag "quotes"
```

| File | Purpose |
|---|---|
| `QuotesApi/Caching/QuoteListCache.cs` | Key, expiry, loading and invalidation |
| `QuotesApi/Extensions/CachingExtensions.cs` | HybridCache and Redis registration |
| `QuotesApi/Quotes.Tests.Integration/Caching/QuoteListCacheTests.cs` | 7 tests |
| `QuotesApi/load/hybrid-cache/` | Benchmark |

## Settings

The cache is off by default. To turn it on, set `Cache__Enabled=true` and `ConnectionStrings__Redis=<host:port,password=...>` as environment variables.

## Design

- **A small record is cached, not the `Quote` entity.** The entity has private setters and hidden owner fields, so it would not survive serialization to Redis.
- **The shared query has its own DbContext.** If it used the first request's, that request disconnecting would break the query for everyone waiting.
- **Redis is optional at run time.** A failed read counts as a miss. A failed invalidation is logged, because the change is already saved.
- **Stampede protection works per process.** HybridCache joins concurrent misses inside one instance. Redis holds no lock, so two instances can each run the query once.

## Results

One machine (8 cores), SQL Server and Redis in Docker, 10,000 quotes, 50 users sending requests back to back for 20 s, page 1 with size 10. Three runs each, in alternating order.

| | Cache off | Cache on |
|---|---|---|
| Database queries per second | 6,205 / 7,055 / 7,016 | 0.05 in every run (1 query in 20 s) |
| Requests per second | 6,205 / 7,055 / 7,016 | 50,462 / 56,610 / 54,417 |
| p99 latency | 24.2 / 17.5 / 17.2 ms | 3.5 / 2.9 / 3.1 ms |
| Hit rate (memory or Redis) | none | 99.99% |

**Stampede:** 100 simultaneous requests for one uncached page, five rounds.

| | Cache off | Cache on |
|---|---|---|
| Queries per round | 100 | 1 |
| Requests that joined a running query, all rounds | none | 495 of 500 |

**Restart:** a new API process served its first request from Redis, with 0 list queries and the same body.

**Redis not answering:** the first uncached request took 1.19 s and the next one 0.03 s. Both returned 200.

Queries are counted by SQL Server (`sys.dm_exec_query_stats`), hits and joins by HybridCache's EventSource, and latency by k6. With the cache off, SQL Server's count equals k6's request count exactly.

These load runs are a best case: one page and no writes. Traffic spread over many pages, or frequent writes, lowers the hit rate.

Evidence: [benchmark-output.txt](evidence/benchmark-output.txt), [benchmark-results.jsonl](evidence/benchmark-results.jsonl), [test-results.txt](evidence/test-results.txt), and the raw counters in the `.csv` files.

To repeat it: `dotnet build -c Release` in `QuotesApi`, then `load/hybrid-cache/run-benchmark.sh <output-folder>`.

## Limits

- A read that is already running during a write can put the old list back for up to 60 s.
- Other running instances are not told about an invalidation, so they can also serve the old list for up to 60 s.
- Any write clears every cached page, not only the pages it affects.
- Changes made directly in the database are visible only after expiry.
