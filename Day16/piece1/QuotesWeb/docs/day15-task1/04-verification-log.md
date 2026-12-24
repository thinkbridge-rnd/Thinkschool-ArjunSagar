# Day 15 Task 1 — verification log

Every result here was actually run. Anything not run is listed in §10 as not done.

**How to read this log.** Four kinds of record are kept apart:

| Kind | Where | Status |
|---|---|---|
| Original results, before the independent review | §1–§6, plus `02-characterization/` (commit `8e04ac1`), `03-agent-output/`, and `05-browser/browser-main-output.txt` / `browser-apidown-output.txt` | Historical; not modified |
| Independent review corrections R1–R3 | §7 and `06-review-corrections/` | Reproduced first, then corrected |
| Final automated results, after R1–R3 | §12 | Run on the final code |
| Manual observations by the user | §13 and `screenshots/` | As reported by the user; no other manual check is claimed |

## 1. Baseline and characterization (committed before any production change)

| Commit | Content |
|---|---|
| `17e2676` Day 15 Task 1: Copy completed Signal Forms application as the HttpClient baseline | `Day14/piece2` at `ef668e0` copied into `Day15/piece1`. 265 tracked files; paths, blob hashes and modes are identical. |
| `8e04ac1` Day 15 Task 1: Characterize the existing Quotes API contract before interceptor migration | `scripts/contract/` (test and runner), `docs/day15-task1/01-brief.md` and `02-characterization/`. 13 of 13 cases passed against the real API, in two runs on fresh databases. |

Nothing in either commit has been modified since, with one exception: the *live* contract test and runner in `scripts/contract/` received the R2 safety correction (§7). The originals stay in `8e04ac1` and, byte-identical, in `02-characterization/`.

## 2. Implementation (Day15/piece1/QuotesWeb only; QuotesApi unchanged)

**Interceptor order.** `provideApiHttp()` = `provideHttpClient(withInterceptors([authInterceptor, errorMappingInterceptor, retryInterceptor]))`.
The first interceptor is the outermost:
- A request passes auth → error mapping → retry → backend.
- A failure comes back through retry → error mapping → auth.
- Retry therefore sees the raw `HttpErrorResponse` of every attempt and re-sends the already-authorized request.
- Error mapping converts only the final failure into an `ApiError`.
- `app.config.ts` and every spec use this same provider.

**Auth scope (`authInterceptor`).** A token is attached only when all of the following hold:
- `POST`;
- the normalized path is exactly `/api/quotes` (`new URL(url, document.baseURI)`, so dot segments are resolved and the query is ignored);
- the origin equals the page's origin;
- no `Authorization` header is already set;
- the user is signed in.

Everything else is sent without a token: public GETs, `/api/auth/login`, `/api/auth/logout`, other origins, and paths that differ by a trailing slash, letter case or percent-encoding. Those fail closed. An explicit header is never replaced. Each execution gets its own copy of the request's HttpContext, with every other entry kept and `AUTH_SESSION` set to the id of the session whose token was attached, or explicitly `null`. The caller's context is never written to. The error mapper reads `AUTH_SESSION` when it forwards the request. (Both are R1 corrections, §7.)

**Session counter.** `AuthService` keeps `{ id, token }`. The id increases with every sign-in and is never reused.
- `ApiError.session` is the id that authorized the failed request. It is `null` when none of ours did, for example an explicit header supplied by the caller.
- `QuoteCreate` on a 401:
  - same session: ends the session, as before;
  - an earlier session: keeps the current one and shows "was not added because you signed out…", as before;
  - `session: null` (no app token attached): keeps the session and shows "was not added because the request was not authorized…" (R3, §7).
- This now also holds when a new sign-in receives the same token string.

**Retry (`retryInterceptor`):**

| Setting | Value |
|---|---|
| Methods retried | GET only. HEAD was also included in the first implementation and removed by final correction F1 (§12) to match the approved policy. |
| Statuses retried | 0, 408, 429, 502, 503, 504 |
| Never retried | 500, every other 4xx, HEAD, POST, PUT, PATCH and DELETE |
| Retries | 2 (3 attempts). Backoff 500 ms, then 1000 ms. |
| Retry-After | A valid value (delay-seconds, or an HTTP-date ending in GMT) gives a wait of max(backoff, Retry-After). Above 4 s it is not retried, so a retry never comes earlier than the server asked. An invalid value is ignored. |
| Maximum wait before the final error | 1.5 s without Retry-After; 8 s (2 × 4 s) with it. The three attempts' own durations come on top. |
| Cancellation | The delay is an rxjs `timer` inside the request Observable, so unsubscribing cancels both the pending attempt and the pending timer. |

**`ApiError`:**
- Fields: `kind`, `status`, `fieldErrors` (a `Map` of string messages from `errors` only), `session`, and a generic `message`.
- `kind` is one of network, validation, badRequest, unauthorized, forbidden, notFound, unavailable, server, invalidResponse or http.
- It never carries the server's `title`, `detail`, `type`, `traceId`, the raw body, response headers or the URL.

**Consumers:**
- **Explorer and detail:** `ApiError.message`, with wording identical to before. Detail 404 is `kind === 'notFound'`.
- **Sign-in:** reads the status from `ApiError`.
- **Create:** `messagesFor('author' | 'text')` feeds Signal Forms submission errors before focus, as before, plus the session check.
- **`QuotesApiService.createQuote(body)`:** no longer takes a token or builds the header.

## 3. Original generated output

The 12 production files were copied to `03-agent-output/` before any compile, test or review; that folder's `README.md` lists their SHA-256 hashes.

After all tests, mutation checks and the browser verification, the production source was still byte-identical to that snapshot. No test-driven correction to production code was needed; every adaptation in §4 is in spec files.

The independent review then led to corrections in three files: `http/auth.interceptor.ts`, `http/error-mapping.interceptor.ts` and `quotes/quote-create.ts` (§7). The other nine production files are still identical to the snapshot, which itself is unchanged.

## 4. Tests

`ng test`: **12 files, 249 tests, all passing** after the review corrections. There were 246 before them, and the baseline had 9 files and 168 tests. The 3 review reproductions are listed in §7.

**Existing tests adapted.** The 168 tests are kept with their assertions; only what the new design requires changed.
- **7 specs:** `provideHttpClient()` → `provideApiHttp()`, so every component test runs the real interceptor chain.
- **`quotes-api.service.spec`, 2 tests:**
  - `createQuote(body)` sends no header of its own; the header assertion moved to `auth.interceptor.spec`.
  - Errors are `ApiError` with the same status.
- **Explorer (3 tests) and detail (1 test):** these fail with a transient error (network error or 503), so they now answer all 3 attempts before checking the error state. They also check that the loading state stays while retries are pending.
  - The helper fakes only `setInterval`/`clearInterval`, which rxjs timers use.
  - Faking `setTimeout` as well hung `fixture.whenStable()`, because Angular's zoneless scheduler uses `setTimeout`. This was found and fixed in the spec on the first try.

**New tests (+78):**

| File | Tests | Covers |
|---|---|---|
| `http/auth.interceptor.spec.ts` | 19 | Attached to POST /api/quotes (relative, absolute same-origin, dot segments, query). Not attached to public GETs, login, logout, DELETE, another origin, protocol-relative, another port, another scheme, trailing slash, case or percent-encoding, or while signed out. An explicit header is never replaced and its 401 has `session: null`. Login and logout carry no token. A new session id is issued for the same token. |
| `http/retry.interceptor.spec.ts` | 37 | Timing (nothing at 499 ms, a retry at 500 ms; nothing at 999 ms, a retry at 1000 ms). Each retryable status. Exhaustion (3 attempts, then an `ApiError`, no 4th). No retry for 400/401/403/404/409/422/500, or for POST/PUT/PATCH/DELETE. Retry-After: seconds, 0, an HTTP-date, over the cap (no retry), invalid (backoff), and an 11-case parser table. Cancellation during an attempt (`req.cancelled`) and during the wait (timer count 0, nothing sent). |
| `http/api-error.spec.ts` | 18 | The actual characterized ValidationProblemDetails, the malformed-JSON 400 and the 404 bodies. Generic messages for 401/403/409/500, with a hostile title/detail never kept. An empty, string, HTML, array or wrongly shaped body yields no field errors and doesn't throw. A `__proto__` key stays as data. Network. A 2xx parse failure. |
| `quote-create.spec.ts` | +1 | A 401 for an earlier sign-in keeps the newer session even when the server re-issued the same token string. |
| `quote-detail.spec.ts` | +2 | A new id while a retry is pending cancels the old timer. Destroying the panel during the wait sends nothing more. |
| `quote-explorer.spec.ts` | +1 | Destroying the explorer during the wait cancels the retry timer. |

**Mutation checks.** Each was applied to the source, the full suite was run, and the source was restored from a copy; `diff -r` confirmed the restore.

| # | Mutation | Failing tests |
|---|---|---|
| M1 | Order `[auth, retry, errorMapping]` (retry sees `ApiError`) | 16 |
| M2 | No origin check in `authInterceptor` | 4 |
| M3 | Retry-After ignored | 3 |
| M4 | Stale-401 check emulating token-string equality instead of session ids | 1 |
| M5 | Explicit Authorization header overwritten | 1 |
| M6 | 500 added to the retryable statuses | 6 |
| M7 | POST added to the retried methods | 4 |

## 5. Production build

`ng build`: OK, no warnings. Main bundle 289.41 kB (Task 2: 283.82 kB), initial total 296.08 kB. After the review corrections: main 289.65 kB, initial total 296.32 kB, still no warnings. Budgets are unchanged. `package.json`, `package-lock.json` and `angular.json` are unchanged. `npm ci` was run from the existing lockfile.

## 6. Real API and browser

**Setup:**
- QuotesApi from `Day15/piece1` on :5193, on a temporary SQLite file.
- A one-off signing key.
- One reader (no `quotes.write`) and one writer, seeded through `Seed__*` on two consecutive starts.
- `ng serve` on :4200 with the unchanged proxy.
- Headless Chrome driven over the DevTools protocol. The script records only *whether* an Authorization header was sent, never its value.

**Main run: 15 of 15 checks passed.** The fresh database was emptied again and restarted before this run. The first attempt stopped at check 8 because of a wrong selector in the script: the header's sign-in panel is also a `dialog.modal`. The script was fixed; the app was not changed. The script and its raw output are in `05-browser/`.

| State | Result |
|---|---|
| Loading | Network latency set to 1500 ms. The skeleton list with `aria-busy="true"` and "Loading quotes…" was shown while GET /api/quotes was pending. |
| Empty | The real empty database showed "No quotes yet" on page 1. GET /api/quotes returned 200, sent without Authorization. |
| Error through retries | Browser set offline, then Refresh. GET was attempted **3 times**, each `net::ERR_INTERNET_DISCONNECTED`. The gaps were **506 ms and 1003 ms**. "Loading quotes" stayed during the retries, then "Couldn’t load quotes" / "The Quotes API could not be reached." appeared after 1540 ms. Back online, Retry recovered. |
| Friendly 4xx | A genuine reader account: POST /api/quotes returned **403** and showed "Your account does not have permission to add quotes." The values were kept, the user stayed signed in, and no `traceId`, `rfc9110` or `Forbidden` text was on screen. |
| Auth scope | Login and logout were sent **without** Authorization. POST /api/quotes was sent **with** it. No GET in the run carried it. |
| Writer | After sign out and sign in as the writer, POST /api/quotes returned **201** with Authorization. The list reload was a GET returning 200 without Authorization, and the created quote was listed. |

**API stopped (observation):**
- With the API process stopped, the Angular dev-server proxy answered **500 `text/plain` with an empty body** (checked with curl and in the browser).
- 500 is not retryable under the approved policy, so the app made **1 attempt** and showed "The Quotes API responded with an error (HTTP 500)." after 87 ms.
- So in local development an API that is down is reported at once and not retried. A production reverse proxy would normally answer 502/503/504, which are retried.
- The policy was left as approved.
- The API was then restarted on the same database.

## 7. Independent review: findings, reproductions, corrections

The independent review approved the implementation, subject to three corrections. Each was reproduced first, with a
test or run that failed against the code as it was, then fixed minimally. Full details are in
`06-review-corrections/README.md`.

| # | Finding | Reproduction (actual failure) | Correction | Regression |
|---|---|---|---|---|
| R1 | `HttpContext` is mutable and shared by every subscription to one HttpClient Observable. The auth interceptor wrote the session into it, and the error mapper read it only when the error arrived. | 2 new tests. One Observable subscribed under session A, then B, then signed out, gave `[2, 2, 2]` instead of `[A, B, null]`: A's delayed 401 was attributed to B. A caller context with `AUTH_SESSION = 99` gave `[1, 1, 1]` instead of `[null, null, id]`, and the caller's own context was overwritten. | A per-execution context copy (other entries kept, `AUTH_SESSION` set explicitly, `null` when unauthorized). The error mapper takes a snapshot of the session at forward time. | Both pass. Mutation check: the shared context with the snapshot only gives `[1, 2, 2]` and `[99, 99, 1]`, so both tests fail and the copy is necessary. |
| R2 | The empty-database check was an ordinary test, so the writing tests still ran when it failed. The runner did not pin the provider, Azure or profiling, and local user secrets hold `Seed:*` and `Jwt:SigningKey`. | The originally committed test on a scratch database holding 1 quote: precondition `✖`, yet `POST /api/quotes` ran, and **1 → 2 quotes**. | Emptiness is checked first in the suite's `before` hook, which throws before sign-in or any write. The runner sets `Database__Provider=Sqlite`, `Azure__Enabled=false` and `Perf__Profiling=false`. The originals are kept unchanged. | The same non-empty database: **13 cancelled, only the prerequisite GET sent, still 2 quotes**. Fresh isolated database: **13 of 13 passed**. |
| R3 | `QuoteCreate` treated a 401 with `session: null` (no app token attached) as "you signed out while it was being sent". | 1 new test (signed in, interceptor sees no session, 401): the alert said "…because you signed out…". | `session === null`: keeps the session and values, and shows "…was not added because the request was not authorized…". The other 401 paths are unchanged. | Passes. The existing same-session and earlier-session 401 tests still pass. |

**Run once after the corrections:** `ng test` 249/249 · `ng build` OK, no warnings, main 289.65 kB · corrected
characterization 13/13 on an isolated database. Backend suites and browser checks were not rerun: the backend,
templates and requests are unchanged.

## 8. What would break if the API contract changed

| Change | Effect in this app |
|---|---|
| List wrapped in an envelope (`{ items, total }`) or the fields renamed (`quote`, `name`) | The explorer would treat the object as the list, and cards would render empty. The typed `Quote[]` is not checked at runtime. The characterization test (`deepEqual` of keys) fails first. |
| Validation keys renamed or nested (e.g. `Draft.Author`, or a non-`errors` property) | `messagesFor('author')` finds nothing. The form shows the generic "could not read the quote (HTTP 400)" instead of field errors. Nothing breaks, but the field mapping is lost. PascalCase `Author` is still matched, because the match ignores case. |
| Validation status changed to 422 | Still mapped as `validation` by `ApiError`, but `QuoteCreate` only handles 400. It would show "HTTP 422" with no field errors. |
| 404 for a missing quote changed to 410 or 400 | The detail panel would show a generic error with Retry instead of "no longer available". |
| Protected endpoint moved, a new one added, or a trailing slash used (`/api/quotes/`) | No token is attached, because the allow-list fails closed. The server answers 401 with `session: null`, so `QuoteCreate` keeps the session and shows "…was not added because the request was not authorized…" (after R3). `PROTECTED_ENDPOINTS` must be updated with any such change. |
| Public GETs made protected | They would be sent without a token and get 401, and the explorer would show "HTTP 401". |
| Login moved, or a token sent to login | Login is not on the allow-list, so no token is ever sent to it. A moved login would 404. |
| A transient status replaced (e.g. 500 for overload instead of 503), Retry-After above 4 s, or Retry-After in an obsolete date format | Not retried, or retried on the plain backoff. See §9. |
| `traceId`/`detail` given new meaning | No effect: the client never reads or shows them. |

## 9. Known limitations (found while verifying; not changed)

- **The local dev proxy turns "API down" into 500**, which the approved policy doesn't retry (§6).
- **Obsolete Retry-After date formats are ignored.** Only delay-seconds and the IMF-fixdate form (`Wed, 23 Dec 2026 10:00:02 GMT`) are honoured. The obsolete RFC 850 and asctime forms, which RFC 9110 says recipients should still accept, are treated as invalid, so the retry would use the plain backoff. QuotesApi sends no Retry-After at all today.
- **Anything thrown that is not an `HttpErrorResponse` becomes `kind: 'network'`.** The UI then shows "could not be reached" rather than surfacing a programming error.

## 10. Not done

- No backend test suites were rerun; the backend is unchanged.
- The browser checks were rerun once after the review corrections (§12). The API-down observation (§6) and layout or accessibility checks were not repeated.
- No axe, screen-reader, keyboard-only or zoom checks; the templates and CSS are unchanged.
- Manual verification is limited to the user-confirmed observations in §13 (UI_1, UI_2, UI_4, UI_6; UI_3 skipped). No other manual checks are claimed.

## 11. Environment and clean-up (final)

Stopped after the final verification. Each process's identity was checked (command and working directory) first:
- QuotesApi, pid 47980, running `bin/Debug/net10.0/QuotesApi.dll` from `Day15/piece1/QuotesApi` on :5193.
- `ng serve --port 4200`, pids 45324/45348, running from `Day15/piece1/QuotesWeb`.

Nothing listens on :5193 or :4200 any more. Deleted from the session scratchpad:
- the temporary SQLite database;
- the env file with the one-off signing key and the reader/writer passwords, which no longer work anywhere;
- the API and ng serve logs;
- the browser script's working copy and its Chrome profiles;
- the mutation backups, test and build logs, and the snapshot hash file;
- earlier: the R2 scratch API's folder.

The contract runner deletes its own `mktemp -d` folder on exit. The unrelated QuotesApi on :5199 (pid 71319) was not touched. Build output (`bin/`, `obj/`, `dist/`, `.angular/`, `node_modules/`) is git-ignored and was left in place.

## 12. Final automated results (after R1–R3)

| Check | Result |
|---|---|
| `ng test` (after F1, below) | 12 files, **250 of 250** passed: 249 after R1–R3, plus the HEAD case |
| `ng build` (after F1) | OK, no warnings. Main 289.64 kB, initial total 296.32 kB. Budgets and packages unchanged. |
| Characterization, corrected runner, fresh isolated database | **13 of 13** passed (`06-review-corrections/characterization-rerun-output.txt`) |
| Browser rerun on the corrected code, fresh empty database, same setup as §6 | **16 of 16** passed (`05-browser/browser-main-output-after-review.txt`). The script gained one check: after the 403 it waits 2 s and confirms exactly one POST was sent. |

**Final correction F1 (after the final verification, requested by the user).**
- The approved policy allows retries for GET only, but the first implementation also retried HEAD.
- The test "never retries %s, even on a transient status" gained a HEAD case. Before the fix it failed: a second HEAD
  request was sent.
- `RETRY_POLICY.methods` is now `['GET']`, and the comments say "Only GET". The HEAD case passes.
- The app sends no HEAD requests, so behaviour and UI are unchanged. The browser checks above were not repeated for
  this change.
- The full suite and the build were then run once (results above). `03-agent-output/` keeps the original HEAD-inclusive
  snapshot unchanged.

Requested points and the automated evidence for each:

| Point | Evidence (final code) |
|---|---|
| **Actual empty-list state** | Browser: a freshly migrated database gave GET `/api/quotes?page=1&size=10` → 200 `[]`, and "No quotes yet" on page 1. This is the real empty state, not a forced empty page. Characterization: the fresh-database list is `[]`, and page 2 is `200 []` at the API. |
| **Retry count** | Browser offline: **3 attempts** (1 + 2 retries), each `net::ERR_INTERNET_DISCONNECTED`, then the error. Unit: `retry.interceptor.spec` "gives up after two retries (three attempts)", with no 4th request. |
| **Backoff timing** | Browser: gaps of **504 ms and 1003 ms**; the error was shown after 1520 ms with loading kept meanwhile. Unit: nothing at 499 ms, a retry at 500 ms; nothing at 999 ms, a retry at 1000 ms. Retry-After cases are also covered. |
| **No retry on POST (or any non-GET)** | Browser: reader 403 → **exactly 1 POST** after a 2 s wait. Unit: HEAD/POST/PUT/PATCH/DELETE on 503 → one request each. Mutation M7 (POST made retryable) failed 4 tests. |
| **No retry on ordinary 4xx (and 500)** | Unit: GET 400/401/403/404/409/422/500 → one request each. Mutation M6 (500 made retryable) fails 6 tests. Browser: the 403 above. The detail 404 is shown at once (`quote-detail.spec`). |

## 13. Manual observations (user-confirmed)

Screenshots were taken by the user on the running app and copied unchanged into `screenshots/`, with filenames kept.
They were checked: the bearer token value in UI_6 is blacked out, and no password, token or signing key is visible.
The only account name visible is the throwaway `reader@example.test`. UI_1 also shows the browser's tab bar and profile picture.

| Screenshot | What it shows (user's observation) |
|---|---|
| `screenshots/UI_1.png` | **Loading skeleton.** "Loading quotes… · Page 1" with the three skeleton cards, DevTools Network throttling set to *Offline*, and failed `quotes?` requests. |
| `screenshots/UI_2.png` | **Friendly network error and Retry button.** "Quotes unavailable · Page 1", "Couldn’t load quotes", "The Quotes API could not be reached.", and Retry. |
| `screenshots/UI_4.png` | **Reader permission error with preserved draft.** Signed in as `reader@example.test`, "Your account does not have permission to add quotes.", and the typed author and quote kept in the form. |
| `screenshots/UI_6.png` | **POST /api/quotes, Authorization: Bearer (value redacted), actual 403 Forbidden, `Content-Type: application/problem+json`.** The DevTools Headers view: Request URL `http://localhost:4200/api/quotes`, method POST, status 403 Forbidden, and the request's `Authorization` header with its value blacked out. The list shows `quotes?page=1&size=10`, `login` and `logout` before it. |
| UI_3 (empty page) | **Skipped manually**, because the current pagination does not allow navigation to an empty page (the user's reason). Precisely: Next is enabled only after a full page of 10, so an empty later page appears only when the total is an exact multiple of 10. With one or two quotes in the test database it could not be reached. The real empty-list state (a fresh database, page 1, "No quotes yet") is covered by the automated browser runs instead (§6, §12). |

No other manual checks (screen reader, keyboard-only, zoom) are claimed.
