# Independent review: findings, reproductions and corrections

The independent review approved the implementation, subject to three targeted corrections. Each was reproduced first,
with a test or run that failed against the code as it was. Then only the necessary change was made.

The original agent output (`../03-agent-output/`) and the original characterization test and evidence
(`../02-characterization/`, commit `8e04ac1`) are kept unchanged as historical records. Their hashes were re-checked
after the corrections.

## R1: session attribution through a mutable HttpContext

**Finding.**
- `authInterceptor` wrote `AUTH_SESSION` into `req.context`.
- `errorMappingInterceptor` read it only when the error arrived.
- `HttpContext` is mutable, and one `HttpRequest` (with its context) is shared by every subscription to the same
  HttpClient Observable.

**Reproduction** (`http/auth.interceptor.spec.ts`, "session isolation per execution"). The two new tests failed
before the fix:

| Test | Expected | Actual before the fix |
|---|---|---|
| One Observable subscribed under session A, then under session B, then signed out; 401 for each, A's 401 first (delayed) | `[A, B, null]` | `[2, 2, 2]`: A's 401 was attributed to B, and the signed-out request inherited B |
| A caller-supplied context holding `AUTH_SESSION = 99`, used signed out, with a caller header, and signed in | `[null, null, <own id>]`, other entries kept, the caller's context unchanged | `[1, 1, 1]`: every request reported the last stamped session, written into the caller's own context object |

**Fix.**
- `authInterceptor` gives every execution its own copy of the context. All other entries are copied, and
  `AUTH_SESSION` is set to the session actually attached, or explicitly to `null` when no token of ours is attached.
  The caller's context is never written to.
- `errorMappingInterceptor` reads the session when it forwards the request, not when the error arrives.

**Regression.**
- Both tests pass after the fix.
- Mutation check: going back to writing the shared context while keeping the snapshot makes both tests fail again,
  with `[1, 2, 2]` and `[99, 99, 1]`. The snapshot alone fixes A's attribution but not the stale or caller-supplied
  metadata, so the per-execution copy is needed.

## R2: characterization safety (isolation precondition and inherited configuration)

**Finding.**
- The empty-database check was an ordinary first test, so a failure did not stop the writing tests.
- The runner did not pin the database provider, Azure or profiling. Local configuration could leak in: this project's
  user secrets hold `Seed:*` and `Jwt:SigningKey` (key names checked, values not read).

**Reproduction.**
- The originally committed test (byte-identical copy of `02-characterization/quotes-api.contract.test.mjs.txt`) was
  run against an isolated scratch API on :5195 whose database already held 1 quote.
- Result: the precondition failed (`✖`), but `POST /api/quotes` still ran and passed. The database went from **1 to 2
  quotes**. 10 passed, 3 failed.

**Fix** (the live files in `scripts/contract/`; the originals stay in `8e04ac1` and `02-characterization/`):
- The emptiness check is now the first step of the suite's `before` hook, before sign-in or any write. On a non-empty
  database it throws "Aborted before any write: …".
- The recorded empty response is still asserted by a test.
- `run-contract.sh` explicitly sets `Database__Provider=Sqlite`, `Azure__Enabled=false` and `Perf__Profiling=false`,
  in addition to the temporary connection string, a one-off signing key, the seed credentials and
  `OpenTelemetry__ExportEnabled=false`. Environment variables take precedence over user secrets and appsettings.

**Regression.**
- The corrected test against the same non-empty database: **13 cancelled, 0 run**. The only request sent was the
  prerequisite `GET /api/quotes`, and the database stayed at **2 quotes**. The scratch API was then stopped and its
  folder deleted. The raw outputs are `r2-original-test-on-nonempty-db-output.txt` and
  `r2-corrected-test-on-nonempty-db-output.txt`.
- The corrected runner on a fresh isolated database (`CONTRACT_PORT=5195`): **13 of 13 passed**. Output is in
  `characterization-rerun-output.txt`; the redacted responses are in
  `characterization-rerun.responses.redacted.json`. The observed contract is unchanged.

## R3: a 401 with `session: null` was reported as "you signed out"

**Finding.** `QuoteCreate` treated `session === null` like an earlier session, and told the user their quote "was not
added because you signed out while it was being sent", although no application token had been attached at all.

**Reproduction** (`quotes/quote-create.spec.ts`).
- The test signs in, makes `AuthService.session()` return `null` once (for the interceptor's read at send time), and
  answers 401.
- Before the fix the alert contained "…because you signed out…", and the test failed.

**Fix.**
- A 401 with `session === null` keeps the current session and the entered values.
- It shows "Your quote was not added because the request was not authorized. Your quote is kept; try again."
- The earlier-session case (a different id) and the current-session case (sign-out) are unchanged.

**Regression.** The test passes. The existing same-session and earlier-session 401 tests still pass.

## Results after the corrections (run once each)

| Check | Result |
|---|---|
| `ng test` | 12 files, **249 tests passed**: the earlier 246 plus 3 reproductions (R1 ×2, R3 ×1) |
| `ng build` | OK, no warnings. Main 289.65 kB, initial total 296.32 kB. Budgets and packages unchanged. |
| Characterization (corrected, isolated database) | 13 of 13 passed |
| Backend suites, browser checks | Not rerun: the backend is unchanged, and the corrections don't touch templates or requests |
