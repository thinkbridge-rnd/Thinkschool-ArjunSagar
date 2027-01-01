# Day 16 Task 1: verification log

Everything in §1–§8 was run by the agent on 24 Dec 2026; §9 records what the user did by hand. The independent review found one defect, R1 (§8). After its correction the
Angular suite and the production build were rerun; the browser, layout and mutation results are from **before** it and were not
repeated. The user's manual screenshots (§9) were taken **after** the correction.

## 1. Baseline

- PR #30 merged; `main` = `770bb6b`. Branch `day-16-task-1` was created from it.
- `Day15/piece1` and `Day16/piece1` have the same tree hash, `f57c6fd143b6428ce4879b590d894f4b0ad8f24e`: 309 files, identical paths, blobs and modes. Committed unchanged as `fab4130`.
- Baseline Angular suite: 12 files, **250** tests, all passing. (The plan's 249 was wrong.)
- Only dependency change: `@angular/router` 21.2.28.
- The planning API (port 5291) was stopped and its scratch copy, log and database deleted. Its credentials existed only in that process's environment.

## 2. Actual API contract (probed on a throwaway database)

| Request | Result |
|---|---|
| `GET /api/quotes?page=1&size=10` | 200, bare array of `{ id, author, text }`, public |
| `GET /api/quotes/{id}` | 200, one `{ id, author, text }`, public |
| Nonexistent, soft-deleted, 0, -1 | 404, indistinguishable from each other |
| 2147483648, abc, 1.5, 1e0 | 404 (`{id:int}` does not match) |
| `01`, `+1`, `%201` | **200, quote 1** |
| `GET /api/quotes/` (empty id) | **200, the list array** |

The frontend accepts only canonical decimals from 1 to 2147483647. It intentionally rejects `01` and `+1`, which the API accepts, so that each quote has one URL.

The guard is a UI decision, **not a security boundary**: the detail endpoint is public, and the browser run shows the request being sent without a token.

## 3. Results

| Check | Result | Evidence |
|---|---|---|
| `ng test`, after R1 | 16 files, 405 of 405 (the 250 existing tests plus 155 new). Before R1: 402 of 402 | `07-tests/ng-test-output.txt` |
| Production build, after R1 | Initial 386.81 kB (baseline 296.32 kB; warning budget 500 kB). Lazy: `quote-detail` 6.96 kB, `sign-in-page` 1.72 kB | `07-tests/production-build-output.txt` |
| Real Chrome, production build, real API, before R1 | 68 of 68 | `06-browser/routing-check-output.txt`, `.json` |
| Layout, focus and axe at 360, 768 and 1280 px (fixture data), before R1 | Passed; 18 axe scans, 0 violations | `06-browser/layout-check-output.txt` |
| Mutation checks, before R1 | 10 of 10 broken protections detected | `07-tests/mutation-checks-output.txt` |

The existing 250 tests keep their assertions. Their setup now uses the real routes and a signed-in user, card selectors changed from `button` to `a`, and the detail input is set as the route's string `id`.

First browser run: 66 of 68. The two failures were a race in the script (consecutive 404s show the same message, so its wait matched the previous one), not in the app.

## 4. Lazy loading (production build, new Chrome profile, HTTP cache disabled)

| Moment | Detail chunk requests | `GET /api/quotes/3` |
|---|---|---|
| List loaded, signed out | 0 | 0 |
| View details, signed out → `/sign-in?returnUrl=%2Fquotes%2F3` | 0 | 0 |
| Direct URL `/quotes/3`, signed out → `/sign-in` | 0 | 0 |
| After signing in → `/quotes/3` | **1** | 1 (200) |
| Another quote opened | still 1 | |

If the download fails, the page says so, and Try again opens the quote without a reload.

## 5. Guard, parameters, cancellation

- **Return URLs:** only `/quotes` and `/quotes/{one plain segment}` are accepted, and the URL is rebuilt from the checked parts. External, protocol-relative, backslash, encoded, malformed, sign-in-loop and unexpected destinations fall back to `/quotes` (`return-url.spec.ts`). A mistyped id such as `/quotes/abc` is deliberately allowed back, so the user sees why it is invalid; it sends no request.
- **Missing id:** `/quotes`, `/quotes/` and `/quotes//` are the list. `GET /api/quotes/` is never sent.
- **Invalid ids:** 0, -1, 1.5, 1e0, 01, +1, %201, 2147483648, 99999999999, %2F and abc show "not a valid quote link" with no detail request.
- **Real 404s:** 999 (nonexistent), 4 (soft-deleted) and 2147483647 each make one request and show "no longer available".
- **Rapid 1 → 2 → 3:** Chrome reports requests 1 and 2 as cancelled.
- **Valid → invalid during a retry delay:** no second attempt.
- **Session ends** (sign-out or a current-session 401):
  - an open quote is removed in the next render;
  - a pending request is cancelled, and a pending retry never fires;
  - a navigation still waiting for its chunk is aborted, and the late chunk opens nothing;
  - the Add-quote draft survives. A stale 401 from an earlier session does not close the new session's quote.

## 6. View Transition (observed animations, not configuration)

| Case | Observed on `document.getAnimations()` |
|---|---|
| List → detail | `::view-transition-new(quote-detail)` running `detail-in`, 200 ms |
| Detail → detail | old and new `quote-detail` cross-fading |
| Detail → list (Back) | `::view-transition-old(quote-detail)` running `detail-out`, 200 ms |
| `prefers-reduced-motion: reduce` | no `::view-transition` animation; the content changes at once |
| `startViewTransition` removed before load | guard return, switching and Back all work |

A frame frozen at 80 ms: `06-browser/automated-screenshots/transitions-1-mid-transition.png`. "Unsupported" was simulated in Chrome; no browser without the API was used.

## 7. What breaks if the API changes

Observed by replacing responses in Chrome (production build) and in `contract-change.spec.ts`. The real API was not changed.

| Change | Observed |
|---|---|
| Detail endpoint moves, so `/api/quotes/{id}` is 404 | The list works. **Every** quote says "no longer available… may have been deleted", which is misleading: the UI cannot tell a moved endpoint from a deleted quote. |
| `id` renamed | Quotes are listed without a number. Every card links to `/quotes/undefined`, which is rejected as an invalid link, with no detail request. A valid URL such as `/quotes/2` still loads the quote, with a blank number ("Quote #"). There is no error message or production console error. |
| `id` becomes a GUID | Cards link to the GUID, which the parameter check rejects. No detail request is sent. |

A renamed `id` fails quietly because responses are typed, not validated, at runtime. The places to change are `quote.model.ts`, `quotes-api.service.ts`, `quote-id.ts`, and the `:id` route with its links.

## 8. Independent review finding R1

- **Finding (reviewer):** `leaveDetail()` in `quote-explorer.ts` navigated away only when `detailOpen()` was true. While a quote is being opened from `/quotes` and its lazy chunk is still loading, `detailOpen()` is false, so changing page did not cancel it.
- **Reproduction, on the unmodified code** (`05-corrections/R1-before.txt`, 3 failed, 51 passed):

| Test in `app.routes.spec.ts`, chunk held back | Expected URL | Actual URL |
|---|---|---|
| View details on 3, then Next | `/quotes` | `/quotes/3` |
| On page 2, View details on 12, then Previous | `/quotes` | `/quotes/12` |
| Signed out, View details on 3, then Next while the sign-in chunk loads (added by the agent: same cause) | `/quotes` | `/sign-in?returnUrl=%2Fquotes%2F3` |

- **Correction:** when no quote is open, `leaveDetail()` calls `abort()` on the router's pending navigation. When one is open, it still navigates to `/quotes`, which supersedes any pending navigation.
- **Regression result:** all three pass. The requested page stays displayed, the URL stays `/quotes`, no panel opens and no detail request is sent; a quote can still be opened afterwards. Full suite 405 of 405, so the guard, history, focus, cancellation and lazy-loading tests are unaffected. The production build succeeds, with `quote-detail` still a separate lazy chunk.
- R1 was verified in the Angular tests, not in a real browser.

## 9. Manual verification by the user (after R1)

Five screenshots taken by the user in a Chrome Incognito window (Disable cache and Keep log on), against the post-R1 production
build (`main-A3Y5XQTV.js`) and the real API on a temporary database. The user reports that ChatGPT also reviewed them. The agent
then inspected each image and confirmed the following; it did not take them.

| Screenshot | Observed |
|---|---|
| [UI_1.png](screenshots/UI_1.png) | Signed out: 10 quotes, page 1. Eight requests, all 200, including the list API `quotes?page=1&size=10`. The detail chunk `chunk-RMDJR3NP.js` is absent. The address bar is not in the picture; the `quotes` document request is (`utm_source=chatgpt.com` came from the link that was clicked, not from the app). |
| [UI_2.png](screenshots/UI_2.png) | Guard redirect: `/sign-in?returnUrl=%2Fquotes%2F3` with the sign-in form. The sign-in chunk `chunk-5BN56BQB.js` loaded (200). The detail chunk and any detail API request are absent. "Email is required." is the form's normal message for an empty field that lost focus. |
| [UI_3.png](screenshots/UI_3.png) | Signed in, at `/quotes/3`: quote 3 by Katherine Johnson. After the network log was cleared, `chunk-RMDJR3NP.js` 200 and the detail request `3` (xhr) 200. |
| [UI_4.png](screenshots/UI_4.png) | `/quotes/abc`: "This is not a valid quote link", with the list still shown. The `abc` entry is the page's own document request; there is no detail xhr. |
| [UI_5.png](screenshots/UI_5.png) | `/quotes/4` (soft-deleted): "This quote is no longer available". The `4` document is 200, the detail xhr `4` is 404, and the list is still shown. |

- **Files:** unmodified copies. The fifth was named `UISS_5.png` in the user's folder and is stored as `UI_5.png`.
- **Secrets:** none visible. The password field is empty in UI_2; only the throwaway account name `routing-check@example.test` appears. The files contain no text metadata.
- **What this does not cover:** the 68 browser checks and 10 mutation checks (§3) are earlier, pre-R1 results and were not repeated. The optional manual check of the R1 race was not reported as done, so R1 rests on its automated regression tests (§8).
- **Afterwards:** the temporary web server and API were stopped, and their database and login were deleted.

## 10. Known behaviour and limits

- Anonymous users can no longer open a quote. This is the approved UX change.
- The session is in memory, so a browser reload on a quote goes to sign-in, then back to that quote. The list restarts at page 1.
- List pages and searches are not in the URL, so Back does not step through them.
- The access token's 15-minute expiry is not tracked, as before. The guard sees a session until sign-out or a 401.

## 11. Not done

- Browser, layout and mutation runs after R1 (the review asked for the suite and build only).
- The optional manual check of the R1 race in a real browser.
- Backend suites: not rerun. `QuotesApi` is unchanged from the baseline commit.
- Browsers other than Chrome; screen readers.
- Final commit, push, pull request and deployment.
