# Day 16 Task 2: verification log

§1–§9 were run by the agent on 24 Dec 2026. The user's independent review (§9) changed tests only, not production code. The user then built
and checked the application by hand (§10).

## 1. Baseline

- PR #31 merged; `main` = `0a894a3`. Branch `day-16-task-2` was created from it.
- `Day16/piece1` and `Day16/piece2` have the same tree hash, `05e59cb4759fd26d39b3b882bc7486481d59ec63` (384 files). Committed unchanged as `ed4f3d8`.
- Baseline Angular suite: 405 of 405. No dependency was added; the backend is unchanged, so its suites were not run.

## 2. The API, as it really answers (throwaway database)

| Request | Result |
|---|---|
| `GET /api/quotes?page=1&size=10` | 200, public, bare array of `{ id, author, text }`, ordered by `id`, no total |
| Empty library, or a page past the end | 200, `[]` |
| Exactly 10 quotes, `page=2` | `[]`: a full page does not prove that another follows |
| `page=0`, `size=0`, `size=101` | 400 with `errors.page` / `errors.size` |
| `POST /api/quotes` | 201 `{ id, author, text }`, trimmed, `Location: /api/quotes/{id}`; 401 anonymous; 400 invalid |
| 11th quote, author "AAA …" | id 11, on **page 2** |
| `DELETE /api/quotes/3`, then page 1 | Quote 11 moves up to page 1; `GET /api/quotes/3` → 404 |

## 3. Results (final production code; before the two test additions of §9)

| Check | Result | Evidence |
|---|---|---|
| Angular suite | **435 of 435** in 17 files (405 + 30 new) | `07-tests/ng-test-output.txt` |
| Production build | OK, initial 387.44 kB (was 386.81); `quote-detail` and `sign-in-page` still lazy | `07-tests/build-output.txt` |
| List state in real Chrome, real API, from an empty library | **28 of 28** | `06-browser/state-check-output.txt` |
| Task 1's routing checks in real Chrome, real API | **68 of 68** (first run 67; see T5 in `05-corrections/`) | `06-browser/routing-check-output.txt` |
| Layout, focus and axe at 360/768/1280 px (fixture data) | Passed, 18 axe scans, 0 violations | `06-browser/layout-check-output.txt` |
| Mutation checks (3 spec files, scratch copies) | **11 of 11 detected**, one of them by the compiler | `07-tests/mutation-output.txt` |

## 4. States and edges exercised

"Browser" means the production build with the real API. Its *held* answers are the API's own, paused in Chrome after the server had answered.
Only the 500 and 503 answers are made up.

| State or edge | Observed | Where |
|---|---|---|
| Loading | Skeleton, "Loading quotes…", tab title | spec, browser |
| Empty library / search without matches | Two different messages; an empty library stays "No quotes yet" while searching | spec, browser |
| Error on page 2, then Retry | Error names page 2; the loaded page stays 1; Retry requests page 2 | spec, browser |
| Refresh during a request (three clicks) | First two cancelled, only the last is stored | spec, browser |
| Creation during a request | The held older answer was `[]`, the newer had quote 1. The older request was cancelled; the list showed quote 1 and kept it | spec, browser |
| Two creations close together | First reload cancelled; one loading period; both quotes in the final data | spec, browser |
| Refresh or creation while a retry waits | `503`, then one new `200`; the old retry was not sent within 2.5 s | spec, browser |
| Search typed during a request | No request; applied to what then loads | spec, browser |
| Leaving during a request, or while a retry waits | Request cancelled; retry never sent | spec, browser |
| Coming back | Skeleton rather than old quotes, one fresh request, same page and search | spec, browser |
| Next ignored (a request is pending) | Page 2 not requested; the open quote, or the one still being opened, is kept | spec; open quote also in browser |
| Next accepted | Open quote closes; a pending one is abandoned (Task 1's R1) | spec, browser (open quote) |

## 5. What breaks if the API contract changes

Observed with changed responses (`contract-change.spec.ts`, `07-tests/contract-observations.txt`). The untouched baseline gave identical list
results, so none of this is new. It is documented, not handled: runtime validation is out of scope.

| Change | What the user gets |
|---|---|
| `GET /api/quotes` returns `{ items, total }` | An empty area, **no error message**, title "undefined quotes · Page 1 …", a rendering error in the console |
| It returns `null` | The loading skeleton **never goes away** |
| It moves (404) | A clear error with Retry |
| `author` renamed | Rendering the card fails, and so does the first search |
| `id` renamed | Quotes are listed, but every card links to `/quotes/undefined` |
| `id` becomes a GUID | Cards link to it, but the detail route rejects it as invalid; no request |
| `GET /api/quotes/{id}` moves | The list works; every opened quote says "no longer available" |

TypeScript catches none of these: `Quote[]` is a promise about the response, not a check.

## 6. Existing tests that were changed

Only `quote-explorer.spec.ts`. No assertion was removed or weakened.

| Tests | Change | Why |
|---|---|---|
| 3 × `filteredQuotes computed` | Quotes arrive through a list response instead of `cmp.quotes.set(…)`; the term through `store.search(…)` | Both signals are private now |
| Failed navigation + Retry; `reloadAfterCreate …` | `cmp.page()`, `targetPage()`, `searchTerm()` read from the store | They moved |
| Zoneless rendering | `cmp.searchTerm.set(…)` → `store.search(…)` | Read-only now |

Also changed: Task 1's Chrome driver moved from `routing-check.mjs` to `scripts/browser.mjs` to share it, and that check now waits for the list before one axe scan (T5).

## 7. Bugs and wrong assumptions

- **Production code:** verification found no defect; the final files equal the original snapshots.
- **Wrong assumptions in the plan, caught by the user's review:** P1–P4 in `05-corrections/README.md`.
- **Mistakes in the agent's own tests and scripts:** T1–T5, same file.
- **Independent review of the implementation:** the user approved the architecture, scope, request coordination, page consistency and
  navigation handling, and raised R1 (§9): no production defect, two test gaps closed.

## 8. Limits

- **No runtime immutability.** `readonly` types stop direct changes when compiling; the objects are not frozen (§9).
- Whether the server finished a cancelled request was not measured. In the browser check it had already answered.
- The store shows whatever the server returned last. A quote created by someone else appears only after the next load.
- After a failed page change, Previous is disabled and Retry or Refresh is the way on. Task 1 behaves the same.
- Chrome only.

## 9. Independent review: R1, exposed collection references

Question: can a consumer change the exposed quotes, and would the computed values then disagree?

| Question | Finding |
|---|---|
| Inferred types (from the compiler's declaration output) | `quotes` and `filteredQuotes` are both `Signal<readonly Quote[]>`; calling them gives `readonly Quote[]`, although `filter()` itself returns `Quote[]` |
| Direct changes in ordinary typed code | **Rejected.** 15 attempts, 15 compile errors: `push`, `sort`, `splice`, index and `length` writes, `id`/`author`/`text` through both collections, `set` on both signals. Assigning either collection to `Quote[]` is rejected too |
| What still compiles without a cast | Writing through a **mutable object type** (`const q: { id: number; author: string; text: string } = store.quotes()[0]; q.text = 'x'`) and `Object.assign(store.quotes()[0], …)`. TypeScript does not check `readonly` properties on assignment, so types cannot close this |
| Does the application do any of this? | No. Outside the store only the explorer's template reads the collections |
| Did the existing tests cover it? | **Not fully.** See the gaps below |
| Runtime change after a cast: are cached values stale? | **Yes**, see the next table |

Observed in a scratch copy, by deliberately casting to `Quote[]`:

| Action | `quotes().length` | `matchCount` | Other |
|---|---|---|---|
| 9 quotes loaded | 9 | 9 | `canGoNext` false |
| `push` a tenth | 10 | **9** | `canGoNext` still **false**, though a page of 10 would give true |
| Search, then clear it | 10 | 10 | `canGoNext` still false |
| Next successful load | 9 | 9 | Consistent again |
| `length = 0` | 0 | **9** | `view` still **`list`**, not `empty` |

The cause: a signal notifies its dependants when it is set, not when the object inside it changes.

**Conclusion: no production defect, no production change.** Only code that bypasses the types, or writes through the alias described above, can cause this.
Freezing or cloning every response would guard against something the application does not do. It remains a documented limitation.

**Test gaps found and closed** (`07-tests/review-gap-mutations.txt`):

| Change made on purpose, in a scratch copy | Tests before | Tests now |
|---|---|---|
| `readonly` removed from `Quote.id` | not detected | detected (compiler) |
| `readonly` removed from `Quote.author` | not detected | detected (compiler) |
| `readonly` removed from `Quote.text` | detected | detected (compiler) |
| An ignored Previous still closes or abandons the quote | not detected | detected |

**Also confirmed**

- Page changes: accepted Next and Previous abandon a quote being opened (Task 1's tests); ignored Next and, now, Previous keep it. The same is tested for an open quote.
- Creation and Refresh supersede a pending list request, and drop a waiting retry (specs and browser check, §4). In the specs, Refresh against a waiting retry is tested on `store.load()`, which is what Refresh calls.
- The original snapshots match their hashes, and the final production files still equal them.
- P1 (`05-corrections/README.md`) is attributed to the user's plan review. The plan's wrong sentence is still in `02-approved-plan.md`, the user's correction in `03-approval-and-corrections.md` (item 4), and the corrected statement in the comment in `quotes.store.ts`.

**Run for this review:** the three affected spec files, 119 of 119 (`07-tests/review-focused-output.txt`), including one new test. Production code did not
change, so the full suite (435 of 435 before the addition), the build and the browser checks were not repeated.

## 10. Manual verification by the user

Production build by the user (`npx ng build`): successful, initial bundle 387.44 kB, estimated transfer 103.31 kB; `quote-detail` and
`sign-in-page` still lazy. Real local API, temporary databases, Chrome. The user inspected and approved all seven screenshots. The agent viewed
them too: they agree with the results below, and the only account shown is the temporary `routing-check@example.test`.

| Screenshot | Verified |
|---|---|
| [UI_1.png](screenshots/UI_1.png) | Empty database: `GET quotes?page=1&size=10` returned `[]`; "No quotes yet"; Previous and Next disabled |
| [UI_2.webp](screenshots/UI_2.webp) | 3G, three requests: loading skeleton, the first two cancelled after 149 ms and 167 ms, the third pending. This shows cancellation in the browser, not that the server stopped processing them |
| [UI_3.webp](screenshots/UI_3.webp) | Search `zzz`: 0 of the 10 loaded quotes match, no HTTP request, Next still enabled |
| [UI_4.webp](screenshots/UI_4.webp) | Offline, page 2: three failed requests (the first and two automatic retries), a friendly error, "Page 2", Retry |
| [UI_5.png](screenshots/UI_5.png) | Back online, Retry: page 2 loaded, 200 in 21 ms, without reloading the browser |
| [UI_6.webp](screenshots/UI_6.webp) | Quote #26 by AAA created: 201 in 11 ms, then `GET` page 1, 200 in 4 ms; the form was reset |
| [UI_7.png](screenshots/UI_7.png) | Pages 2 and 3: 200 in 20 ms and 8 ms. Quote #26 is last on page 3, so the server decides the order; Next disabled |

The files are byte-identical copies of the user's originals, in their original formats (`screenshots/SHA256SUMS`).

**Incidental change removed:** the manual build had enabled Angular CLI analytics and written an `analytics` ID to `angular.json`. Only that line was
removed; the file equals the baseline again.

**Test counts, precisely:** the full suite last ran at 435 of 435, before the review's test additions. After them, only the three affected spec
files were run: 119 of 119. The full suite has not been run with the additions.
