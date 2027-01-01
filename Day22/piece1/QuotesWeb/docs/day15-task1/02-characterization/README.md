# Characterization of the Quotes API contract (before interceptor migration)

Written and run **before any production frontend code changed**. The baseline (`Day15/piece1`, a verified identical copy of
`Day14/piece2` at `ef668e0`) was committed on its own first. No interceptor, service or component code exists yet.

## What runs

| File | Purpose |
|---|---|
| `scripts/contract/quotes-api.contract.test.mjs` | The test: 13 cases, Node 24 built-in `node:test` + `fetch`, no dependencies. |
| `scripts/contract/run-contract.sh` | Builds `../QuotesApi`, starts it on a brand-new SQLite file in a private `mktemp -d` folder, runs the test, then stops the API and deletes the folder. |
| `quotes-api.contract.test.mjs.txt`, `run-contract.sh.txt` (here) | Byte-identical snapshots of the two files above as they passed (SHA-256 `18e65fb5…`, `e2b2bad2…`). |
| `api-responses.redacted.json` (here) | Every request and actual response of the first green run. Tokens, passwords and the varying `traceId` are replaced by placeholders. |
| `test-output.txt` (here) | The green output of two consecutive runs, each on its own new database. |

Run from `Day15/piece1/QuotesWeb`: `scripts/contract/run-contract.sh [transcript.json]` (needs .NET 10 SDK, Node 24,
`openssl`, `curl`; port 5193 free or `CONTRACT_PORT` set). It is not part of `ng test`.

## Determinism and isolation

- Each run creates a new database, a random JWT signing key and a random password for one seeded writer
  (`Seed__CanEditQuotes=true`). They exist only in the runner's process environment and are deleted with the folder.
- The first case asserts the list is `[]`, so a reused or shared database fails loudly instead of producing a flaky result.
  The quote created next therefore has to be the only item on `page=1&size=10`, and the test asserts exactly that.
- Expected values were taken from a separate exploratory capture of the real API first (curl, same configuration). The
  assertions were written to match those observed responses, not assumed shapes.

## Observed contract (QuotesApi in Day15/piece1, Development environment)

| Request | Status | Content-Type | Body |
|---|---|---|---|
| `GET /api/quotes?page=1&size=10` | 200 | `application/json; charset=utf-8` | Bare array of `{ id: number, author: string, text: string }`. There is no envelope and no total. Ordered by id. |
| `GET /api/quotes?page=2&size=10` (past the end) | 200 | JSON | `[]` |
| `GET /api/quotes?page=1&size=10` with `Authorization: Bearer not-a-jwt` | 200 | JSON | Same list. The endpoint is public and ignores the token. |
| `GET /api/quotes/{id}` | 200 | JSON | `{ id, author, text }` |
| `POST /api/quotes` with a writer token and `{author:"  Contract Author  ", text:" Contract text. "}` | 201 | JSON | `{ id, author:"Contract Author", text:"Contract text." }` (trimmed). `Location: /api/quotes/{id}` |
| `POST /api/quotes` with a writer token, author `"   "` and a 1001-char text | 400 | `application/problem+json` | `{ type: "…rfc9110#section-15.5.1", title: "One or more validation errors occurred.", status: 400, errors: { author: ["Author is required."], text: ["Text must be at most 1000 characters."] }, traceId }`. The keys are camelCase and there is no `detail`. |
| `GET /api/quotes?page=1&size=0` | 400 | `application/problem+json` | The same ValidationProblemDetails shape, with `errors: { size: ["Size must be between 1 and 100."] }` |
| `POST /api/quotes` with a writer token and malformed JSON | 400 | `application/problem+json` | `{ type: "…#section-15.6.1", title: "Bad Request", status: 400, traceId }`. There is no `errors` object. The `type` link names the 500 section although the status is 400. This is recorded as observed. |
| `GET /api/quotes/{missing}` | 404 | `application/problem+json` | `{ type: "…#section-15.5.5", title: "Not Found", status: 404, traceId }` |
| `POST /api/quotes` without a token | 401 | `application/problem+json` | `{ type: "…#section-15.5.2", title: "Unauthorized", status: 401, traceId }`, with `WWW-Authenticate: Bearer` |
| `POST /api/quotes` with an invalid token | 401 | `application/problem+json` | The same body, with `WWW-Authenticate: Bearer error="invalid_token"` |
| `POST /api/auth/login` with a wrong password | 401 | `application/problem+json` | `{ type: "…#section-15.5.2", title: "Invalid email or password.", status: 401, traceId }` |

Every ProblemDetails response observed here has `type`, `title`, `status` and `traceId`. None has `detail` or exception
text. Only ValidationProblemDetails adds `errors`.

**Not covered by this test:**
- The 403 response for a reader account. Only one seeded user can exist per start; the browser verification in
  phase 2 will cover the 403.
- 5xx responses, `Retry-After` and network failures. The real API cannot be made to produce them on demand without
  changing it; those cases are covered by unit tests in phase 2.

## Result

13 of 13 cases passed, in two consecutive runs on separate fresh databases (see `test-output.txt`). The API process
and the temporary folders were gone after each run, and nothing was left listening on 5193.
