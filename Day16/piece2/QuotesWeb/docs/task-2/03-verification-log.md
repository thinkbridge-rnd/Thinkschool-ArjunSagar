# Task 2 — Verification log (quote detail)

Day 13 Task 2 · `Day13/piece2/QuotesWeb` (Angular 21.2.28 / CLI 21.2.34) against `Day13/piece2/QuotesApi`.
Baseline: the unchanged Day13/piece1 snapshot committed as `06b8f62` (203 files, verified against `2e89892`). Task 1 evidence is untouched in `../01-brief.md`, `../02-agent-output/`, `../03-verification-log.md`.

Status legend: **[automated]** = executed by the agent and its output read · **[API]** = actually observed against the running API · **[pending]** = not yet performed (needs Arjun in a real browser; the agent has no browser tool). Nothing in this file claims a browser observation.

## 1. What was built

- `QuotesApiService.getQuote(id): Observable<Quote>` → `GET /api/quotes/{id}`. No `any`, `inject()` everywhere, no constructor injection, no NgModule, no new dependency, backend untouched.
- `QuoteDetail` (new, standalone, OnPush): `quoteId` signal input, `closed` output. One discriminated-union state, every variant tagged with the id it belongs to (`loading | success | notFound | error`). Stream: `merge(toObservable(quoteId), retries)` → `switchMap` (request cancelled when the id changes) with `catchError` inside, so a failure does not end the stream.
- `QuoteExplorer` (extended): `selectedId` signal; a "View details" button per card (`aria-expanded`, `aria-controls`, label "View details for quote N by AUTHOR"); the panel is rendered before the list in the DOM (above it on narrow screens, a second column from 1080px).
- Behaviour rules implemented: selecting B while A is open switches the same panel (A cancelled) · selecting the open quote again does not refetch but moves focus to the panel · Close/Escape-in-panel closes (request cancelled) and returns focus to the opening card, or to the search box if that card no longer exists · search keeps the panel · Next/Previous/"Back to page N" close it · toolbar **Refresh** reloads the list and re-fetches the open quote · the list's **Retry** reloads only the list · a 404 shows "This quote is no longer available" (no Retry) · list state and detail state are fully independent.
- Accessibility: the panel is a `section` named by its heading (`aria-labelledby`); a persistent polite `role="status"` region announces "Loading quote N" / "Quote N loaded" / "Quote N is no longer available"; errors use their own `role="alert"`; `aria-busy` while loading; Escape is handled only for key events inside the panel; focus moves to the heading when a quote is selected.
- `toObservable` timing: it publishes a changed id one change-detection tick late, so the stored state can briefly belong to the previous id. The displayed `view()` therefore only uses a stored state whose id equals the current `quoteId()`, otherwise it shows loading. Retry and Refresh read the current id at call time (`retries.pipe(map(() => this.quoteId()))`), so they cannot request an outdated id.

## 2. Automated results — [automated]

- `ng test --no-watch`: **45 of 45 passed**, 0 skipped, 4 files (Task 1's 21 unchanged and passing + 2 service + 10 detail + 9 explorer-detail + 3 interleaving).
- The 21 Task 1 tests were run against the new code before any new test was added: 21/21 passed (no regression).
- Production build: succeeded, initial total 182.40 kB (51.73 kB transfer); Task 1 was 151.38 kB.
- Static checks on `src`: 0 `any`, 0 NgModule, 0 constructors with parameters, no `zone.js` in `package.json`.
- Mutation checks (each applied alone, source then restored; restored files `cmp`-identical to the first generated snapshot):
  | Mutation | Tests that failed |
  |---|---|
  | detail: `switchMap` → `mergeMap` | 2 (cancel A→B in the component, and in the explorer) |
  | detail: `view()` shows the stored state without the id check | 1 (the "tick before toObservable publishes the new id" test) |
  | explorer: Next/Previous stop clearing the selection | 1 (page change closes panel and cancels request) |
  | explorer: Refresh stops re-fetching the open quote | 4 |
  | explorer: no search-box focus fallback | 2 |
  | detail: Escape handled on the document instead of the panel | 2 |
- Backend (unchanged copy in `piece2/QuotesApi`, built from its own project files): Release build succeeded, 0 errors, 2 warnings (both NU1903, below); unit **149/149 passed**; SQLite integration **250 passed, 0 failed, 6 skipped** (the SQL Server-only Dapper tests). **SQL Server tests not run** (no Docker; unchanged snapshot).
- No test failed after the first generated implementation was written, so **no correction has been made since the snapshot** in `02-agent-output/`; those files are byte-identical to the live sources. No review finding exists yet; independent review will decide.

## 3. API observations — [API] (first dataset; the dataset was replaced after manual review, see section 7)

Isolated temporary SQLite database (mode-700 directory outside the repo, absolute path, Sqlite provider, Azure/telemetry/profiling off, Development, 127.0.0.1:5193); API process ran `Day13/piece2/QuotesApi/bin/Release/net10.0/QuotesApi.dll`; 25 quotes created through the real API (`POST /api/quotes` → 201 each) with a throwaway user. Dataset: 5 repeated authors; quote 7 is long (~600 chars), quote 12 contains `<b>`, `&`, quotes, accents, Japanese and an emoji, quote 17 contains "Zebra marker".
- `GET /api/quotes?page=1..4&size=10`: 200 each, n = 10 / 10 / 5 / 0, fields exactly `id`, `author`, `text`; empty database earlier returned `200 []` (also via the proxy).
- `GET /api/quotes/{id}` with **no Authorization header**: 200 for all 25 ids; each body equals the corresponding list item (no mismatches); example `{"id":1,"author":"Ada Lovelace","text":"Detail sample 01: Simplicity is prerequisite for reliability."}`, `application/json; charset=utf-8`.
- 404 (all `application/problem+json`, title "Not Found", status 404, with a traceId): id 9999 (missing), 0, -1, `abc`, 99999999999, and a quote deleted through the API (throwaway id 26: GET 200 → `DELETE` 204 → GET 404). There is no 400 for a bad id.
- Through the Angular proxy: list page 3 → 200, `/api/quotes/1` → 200, `/api/quotes/9999` → 404.
- Honest consequence: **the detail response carries no field the list does not already have.** Its value in the app is a fresh, authoritative copy and detection of a quote deleted after the list loaded.
- Database state after seeding: 26 rows (the throwaway id 26 is soft-deleted), 25 active.

## 4. Pending manual browser verification — [pending] (original list; items 8 and the dataset note are superseded by section 7)

To be performed by Arjun at http://localhost:4200 (API on 127.0.0.1:5193, dataset above). Results to be recorded here only when observed.
1. Populated list; each card has a "View details" button; the layout is unchanged when no quote is selected.
2. Select a quote: panel shows loading then the fetched quote; focus is on "Quote details"; the card is highlighted; button reads expanded.
3. Select another quote quickly: the panel never shows the first quote's text after the switch.
4. Close (button and Escape inside the panel): panel disappears, focus returns to the card. Escape in the search box does nothing.
5. Search while open: panel stays; filter the opening card out, close → focus goes to the search box.
6. Next/Previous while open: panel closes.
7. Wide (≥1080px): panel beside the list; narrow/mobile: panel above the list; no horizontal scroll.
8. Quote 7 (long text) and quote 12 (special characters) render safely, with no HTML injected.
9. Keyboard-only and screen-reader pass on announcements (optional).
10. With help from the agent: delete the open quote through the API, Refresh → "no longer available"; stop the API → select/Refresh shows the error alert; restart → Retry recovers; an empty list.
11. Console free of errors; `typeof Zone` is `"undefined"`.

## 5. Deviations from the approved plan

- Two-column layout breakpoint is **1080px** (symmetric growth of the block past the 760px column), not 900px, so the closed layout stays identical to Task 1 and the panel never needs horizontal scrolling.
- Selecting the already-open quote does not refetch, but **moves focus to the panel** (the plan said "nothing happens"); this keeps the control useful for keyboard users.
- The list's **Retry** reloads only the list; only the toolbar **Refresh** also re-fetches the open quote (the plan said "Refresh").

## 6. Warnings and unresolved items

- `npm audit`: **16 findings (15 moderate, 1 high)**, all transitive dev tooling (`@angular/cli`, `@angular/build`); none in the runtime bundle; no fixes applied, no dependency changed.
- Backend `NU1903` (`Microsoft.Bcl.Cryptography` 10.0.2, GHSA-jhxf-6qff-p2jg): the previously deferred finding, not remediated.
- The copied backend folder still contains inherited docs and an inert `.github/workflows/ci.yml` that mention older task paths (not runtime dependencies).
- Known limitation: if the selection changes A→B→A within one change-detection tick, the stored state for A can show for that tick before the new request's loading state replaces it (the id matches, so it is never another quote's data).

## 7. Findings from Arjun's manual UI review, and their corrections

Arjun reviewed the running application and found genuine usability problems. They are recorded here as the review findings they are (they were not found by the agent's tests). `02-agent-output/` is unchanged; the files below now differ from it only by the corrections listed.

**Finding A — the sample data was artificial.** *Original behaviour:* the temporary dataset created by the agent's seeding script had texts like "Detail sample 07: …", the same five sentences repeated, and some sentences attributed to the wrong authors (for example "Premature optimization is the root of all evil" under Alan Turing). *Correction:* the isolated temporary database was recreated from scratch with the existing migrations (only the agent's own API process was stopped; ids start at 1) and 26 real quotes were created through the real API (`POST /api/quotes` → 201 each): no prefixes, no repeated sentences, 6 authors with two quotes each, several long (ids 10, 12, 14 are 286, 203 and 308 characters; Hamlet and Shakespeare's seven-ages quotes are medium). Attributions were chosen from well-documented sources (e.g. Knuth 1974, Dijkstra, Lovelace's notes, Lincoln's Gettysburg Address, Dickens, Austen); the agent cannot independently verify provenance, so a reviewer should spot-check them. The sample data lives only in the temporary database; no repository seed data or backend code changed. [API] 26 rows, 0 soft-deleted; list pages 10 / 10 / 6 / 0; `GET /api/quotes/{id}` equals the list item for all 26 ids; no text contains "sample", "detail" or "zebra".

**Finding B — the detail panel duplicated everything already visible.** *Original behaviour:* list cards showed the full quote text and the detail panel showed the same text, author and id. The detail endpoint returns no additional fields (section 3), so the only way to make the panel worthwhile is to make the list a summary. *Correction:* list cards now show at most three lines of the quote with an ellipsis (`-webkit-line-clamp: 3` / `line-clamp: 3`); the panel shows the complete quote. Truncation is CSS only: the whole text stays in the DOM (and is read in full by screen readers), the API contract is unchanged, and the new "renders a long quote completely" test checks the panel's text is not shortened.

**Finding C — the panel could exceed the screen.** *Original behaviour:* the panel grew with the quote, so a long quote could push its Close button off-screen on desktop, and it could fill the mobile viewport. *Correction:* the panel's height is bounded (`calc(100vh - 40px)` from 1080px up, where it is also sticky beside the list; `70vh` below that, when it sits above the list) and the quote scrolls inside it, with the header and Close button sticky at the top of the panel. Scrolling stays keyboard-reachable because focus starts inside the panel (on its heading).

**Related build warning, fixed.** After these changes the production build warned that `quote-explorer.css` exceeded the 4 kB component-style budget (4.62 kB, then 4.22 kB). Rather than raising the budget, the rules both components duplicated (`.visually-hidden`, the `fade-in`/`pulse` keyframes, the reduced-motion rule and the shared `.button` styles) were moved once into `src/styles.css`. Both components now build with no warning. The explorer's visual styling is otherwise unchanged.

**Verification after the corrections — [automated]**
- `ng test --no-watch`: **46 of 46 passed** (45 + the new long-quote test), 0 skipped.
- Production build: succeeded, no warnings, initial total 181.34 kB (51.76 kB transfer).
- Not repeated, as instructed: backend tests, mutation checks (no signal, cancellation, focus or accessibility logic was touched; only CSS, the panel's markup wrapper and one test).
- No browser verification was performed by the agent. **[pending]** Arjun's visual check: three-line clamp and ellipsis on the long quotes (ids 10, 14; more on a narrow screen), the full text in the panel, the panel staying inside the viewport and scrolling internally on desktop (≥1080px) and on a phone-sized window with Close always visible, and that the list/detail look is otherwise unchanged.

Updated manual-check data (replaces the old dataset in section 4): 26 quotes; long: ids 10 (Dickens), 14 (Lincoln), 12 (Roosevelt); authors with two quotes: Ada Lovelace (1, 15), Alan Turing (2, 16), Edsger W. Dijkstra (3, 17), Donald Knuth (4, 18), Albert Einstein (5, 19), William Shakespeare (11, 24); search examples: "einstein", "bugs", "fear".

## 8. Independent code review — findings, corrections and final results

The independent code review approved the implementation subject to two minor findings. Both are genuine and were present in the agent's first output (`02-agent-output/`), which is preserved unchanged; the two affected files now differ from their snapshots by exactly these corrections.

**Finding 1 — inaccurate `Quote` comment.** *Original:* the doc comment in `quote.model.ts` said the model is returned by "GET /api/quotes and GET /api/quotes/{id}" and that "the endpoint returns a bare array of these". That is true for the list but not for the detail endpoint, which returns a single object (section 3). *Correction:* the comment now says `GET /api/quotes` returns a bare array of these and `GET /api/quotes/{id}` returns a single one. Comment only.

**Finding 2 — `aria-controls` referenced an element that usually does not exist.** *Original:* every "View details" button had `aria-controls="quote-detail"`, but the panel (`id="quote-detail"`) only exists while a quote is selected, so 25 of 26 buttons referenced a missing id. *Correction:* `aria-controls` is now set on the selected card's button only (`[attr.aria-controls]="selectedId() === quote.id ? 'quote-detail' : null"`), so it always points at the open panel. *Regression coverage:* the existing "selecting a card fetches the detail" test now also asserts that the selected button has `aria-controls="quote-detail"`, an unselected button has no `aria-controls`, and the referenced element exists.

**Results after these corrections — [automated], run once as instructed**
- `ng test --no-watch`: **46 of 46 passed**, 0 skipped (no new test; one existing test gained three assertions).
- Production build: succeeded, no warnings, initial total 181.33 kB (51.78 kB transfer).
- Not repeated, as instructed: backend tests (last run: unit 149/149, SQLite integration 250 passed / 6 skipped, SQL Server not run) and mutation checks (the six mutations in section 2 were run on the earlier code; no logic they exercise was touched — only a comment and one attribute binding).
- Browser verification: the agent has not been given the outcome of Arjun's visual check of the section 7 corrections or of the section 4 list; they remain **[pending]** in this log until reported. The review approval above is a code review, not a recorded browser observation.

**Housekeeping — [agent]** The Task 2 API (PID 4547) and Angular dev server (PID 3901, `npx` parent 3879) were stopped after checking their DLL path and working directory, and only the dedicated temporary directory (isolated SQLite database, throwaway credentials, logs) was removed. The unrelated process on port 5199, Docker containers and Azure were not touched. A pattern scan of the changed files for credentials and generated artifacts, and the final `git status`, are reported in the final message; nothing was staged or committed.

## 9. Manual browser observations reported by Arjun, and accurate snapshot comparison

**Manually verified by Arjun in a browser (reported to the agent; the agent did not observe them):**
- Long quotes are truncated to three lines in the list.
- Selecting "View details" displays the complete quote.
- The sample quotes and the overall UI look natural.

**Not verified (remain [pending]; not claimed as passed):** desktop panel height and internal scrolling, phone-sized/mobile layout, keyboard behaviour (focus movement, Escape, Close), rapid switching between quotes, and the error/404/empty states. Item 3 of section 7's "please check" list therefore stays open, and the `aria-controls` change from section 8 has had no browser check.

**Complete comparison of `02-agent-output/` (the first generated output, preserved unchanged) with the current source.** Every difference is a correction made after the first output; nothing else changed:

| File | vs snapshot | Correction(s) |
|---|---|---|
| `quote-detail.ts` | identical | — |
| `quote-explorer.ts` | identical | — |
| `quotes-api.service.ts` | identical | — |
| `quote-detail.html` | differs (+2 lines) | wrapped the state `@switch` in `<div class="detail-body">` for the scrolling panel (section 7, finding C) |
| `quote-detail.css` | differs (+11 / -17) | bounded height with internal scroll (`max-height: 70vh/70dvh`, `calc(100dvh - 40px)` from 1080px), sticky `.detail-head`, new `.detail-body` (finding C); shared rules (`.visually-hidden`, `fade-in`/`pulse` keyframes, reduced-motion, button focus ring) removed because they moved to `styles.css` (build-budget fix) |
| `quote-explorer.css` | differs (+2 / -18) | added the three-line `.card blockquote` clamp (finding B); shared `.button` rules, `.visually-hidden`, keyframes and reduced-motion rule removed because they moved to `styles.css` (build-budget fix) |
| `quote-explorer.html` | differs (1 line) | `aria-controls` set on the selected card only (section 8, finding 2) |
| `quote.model.ts` | differs (comment) | list-array vs single-object comment (section 8, finding 1) |

Not in the snapshot set but also changed by these corrections: `src/styles.css` (+21 lines, the shared rules above, relative to the baseline), `quote-detail.spec.ts` (new long-quote test) and `quote-explorer.spec.ts` (three `aria-controls` assertions). Sections 7 and 8 above describe each correction; the earlier statement that only the two latest corrections differ from the snapshots was incomplete and is superseded by this table.

