# 03 — Verification log

Day 13 · Signals + zoneless + standalone · `Day13/piece1/QuotesWeb` (Angular 21.2.28, CLI 21.2.34) against `Day13/piece1/QuotesApi`.

Each item below says who observed it: **[agent]** = run by the agent and its output read, **[user-confirmed]** = performed by Arjun in a real browser and reported back (the agent had no browser tool and did not observe these itself).

## 1. API contract (what the app depends on) — [agent]

- `GET /api/quotes?page={n}&size={m}`, public. `page` defaults to 1, `size` to 10; `size` must be 1–100, `page` ≥ 1. Invalid values give HTTP 400 (validation problem body).
- Response: HTTP 200 and a **bare JSON array** (no envelope, no total count). Fields actually returned: `id` (number), `author` (string), `text` (string). Deleted and ownership fields are never serialized. Quotes are ordered by `id`; soft-deleted quotes are excluded. A page past the end is `200 []`.
- Observed with a temporary, isolated SQLite database, through the real API and through the Angular dev proxy (identical results):
  - empty database: page 1 → `200 []`
  - 25 seeded quotes: pages 1/2/3/4 → 10 / 10 / 5 / `[]` (ids 1–10, 11–20, 21–25)
  - after deleting quote 13 (`DELETE` → 204; `GET /api/quotes/13` → 404): pages 1/2/3/4 → 10 / 10 / 4 / `[]` (24 active)
  - after deleting the remaining 24 (all `DELETE` → 204): every page → `200 []`. Deletes are soft deletes: the file held 25 rows, all flagged deleted.
- Pagination consequence: there is no total, so the app enables **Next only when a page returns exactly 10 quotes**. An exactly-full last page therefore leads to one empty page, which the app handles (see finding 2).

## 2. Manual browser verification — [user-confirmed]

Arjun performed these in a browser against the running Day13 API and Angular dev server, using the deterministic dataset, and reported them as passed:
populated state; search; pagination; independent updates of the two signals feeding the computed value; Refresh; zoneless operation; responsive layout; loading state; network failure; Retry recovery; real API data changes; empty states.
Specifically reported for the data-change step: after the zebra quote was deleted through the API, clicking Refresh on page 2 reflected the deletion, kept the search term and updated the computed results. The final empty-state check followed the deletion of all quotes.
The agent did not observe the browser, and the exact tab-title strings, pixel layouts and console output were not captured by the agent.

## 3. Genuine review findings (both present in the agent's first output) — [agent: tests]; found by independent review

1. **Stale browser title.** The title `effect()` read only `matchCount()` and `page()`, so while a navigation was pending or had failed the tab still said e.g. "10 quotes · Page 1" although the screen showed page 2 loading/error.
   - Reproduction: tests written first and run against the original code — 21 tests, **3 failed**, 18 passed; received `10 quotes · Page 1 · Quotes Explorer` where `Loading quotes · Page 2 …` / `Quotes unavailable · Page 2 …` was expected.
   - Fix: the effect reads `status()` and uses `targetPage()` for loading (`Loading quotes · Page N · Quotes Explorer`) and error (`Quotes unavailable · Page N · Quotes Explorer`); success keeps `{matchCount()} quote(s) · Page {page()}`. It still only sets `document.title`.
   - Regression tests: loading title for the requested page; unavailable title for the failed target page, then Retry (loading title, then success title).
2. **Unsupported last-page claim.** The empty-page message said "The previous page was the last one." The API gives no total or last-page marker, and records can be deleted between requests.
   - Reproduction: same test run (the third failure).
   - Fix: "No quotes are available on this page. Return to an earlier page." Heading and Back button unchanged.
   - Regression test: page 3 empty → Back → page 2 also empty → Back still offered and no "last one" text → Back reaches page 1.

Other incorrect assumptions that occurred (not Angular defects): the original instructions made the app depend on `Day12/piece2/QuotesApi` (corrected to a self-contained Day13 folder, section 7); the agent's seeding script read the login token from `accessToken` while the real field is `access_token` (HTTP 401, nothing created, corrected).
Before the independent review the agent also ran three temporary mutation checks (switchMap→mergeMap, Retry loading `page()` instead of `targetPage()`, dropping `trim()`); each failed exactly its intended test and the source was restored byte-identical.

## 4. The two signals behind `computed()` — [agent: tests] and [user-confirmed: browser]

`filteredQuotes = computed(...)` reads `searchTerm()` and `quotes()` (both read unconditionally). Tests: with `searchTerm` fixed, changing only `quotes` changes the result; with `quotes` fixed, changing only `searchTerm` changes it; matching is case-insensitive over author and text, and the term is trimmed (whitespace-only means no filter). `matchCount`, `view` and `canGoNext` derive from them. Zoneless rendering test: a signal write is not rendered synchronously but is rendered after `await fixture.whenStable()` with no `detectChanges()` call, and `Zone` is undefined. In the browser the user confirmed both signals update the results independently.

## 5. What would break if the API contract changed

| Change | Effect on the app |
|---|---|
| A field is renamed or removed (`text`, `author`, `id`) | TypeScript cannot check JSON at runtime: cards render blank text/author; once a search term is typed, `filteredQuotes` throws on `undefined.toLowerCase()`; if `id` disappears, `track quote.id` is `undefined` for every card and Angular warns about duplicate keys |
| The array is wrapped in an envelope (`{ items, total }`) | `quotes().length`, `.filter` and `@for` break; every page looks empty or errors |
| Total/page-count metadata is added | Not used. The "full page ⇒ maybe more" heuristic and the empty-page handling remain; they could be replaced |
| Default/max `size` or ordering changes | The app always sends `size=10` and treats exactly 10 as "maybe another page"; a lowered maximum (<10) or different ordering breaks paging/consistency |
| `id` becomes a string or non-unique | Model type is wrong; `track quote.id` can duplicate |
| Auth becomes required on GET | Requests fail with 401 and the app shows its error state (no login flow exists) |
| Route or port changes | `proxy.conf.json` (`/api` → `http://localhost:5193`) must change |

## 6. Intentional limitation and possible improvement

Search applies only to the quotes loaded on the current page; the UI says so ("Search filters only the quotes loaded on this page.") and the no-match message repeats it. A future improvement is **server-side search** (a query parameter such as `q` on the API, with a total count) so search spans all pages. It was not added: it needs backend changes outside this task.

## 7. Independence of `Day13/piece1` — [agent]

- `Day13/piece1/QuotesApi` was copied from commit `7e94f2be0d4bcde844e9dc74918d97460461ea63` with `git archive` (tracked files only): 159 files, verified one by one by git blob hash and executable bit — 0 missing, 0 extra, 0 mismatches. No backend source was edited and no migration added.
- Project references are relative inside the folder (`../QuotesApi.csproj`). The backend was restored and built from its own project files (no old build output), and the API ran from `Day13/piece1/QuotesApi/bin/Release/net10.0`.
- A scan of `.csproj`, `.json`, `.sh`, `.ts`, `.html`, `.css`, `.cs` files found no runtime/operational reference to another task folder. The only remaining mentions are inherited and not used at runtime: prose in the copied docs, and the copied `QuotesApi/.github/workflows/ci.yml`, which names `Day5/piece6/QuotesApi` paths but is inert because GitHub only runs workflows from the repository root.
- The frontend's only stale reference (a doc comment) now says `Day13/piece1/QuotesApi`; the first-generation snapshot keeps the original comment.

## 8. Automated tests and builds — [agent]

| Suite | Executed | Passed | Failed | Skipped |
|---|---|---|---|---|
| Angular (`ng test`, Vitest, 3 files) | 21 | 21 | 0 | 0 |
| Backend unit (`Quotes.Tests.Unit`) | 149 | 149 | 0 | 0 |
| Backend integration, SQLite provider | 250 | 250 | 0 | 6 (the SQL Server-only Dapper tests; they skip when the provider is not SQL Server) |
| Backend integration, SQL Server | **not run** in this task | – | – | – (Docker/SQL Server not used; the snapshot is unchanged from Day 12, where this suite last ran) |

- Angular production build: succeeded, initial total 151.38 kB (43.88 kB estimated transfer). Backend Release build: succeeded, 0 errors, 2 warnings (NU1903, below).
- Backend tests were run once after the copy and not repeated after the frontend fixes (backend unchanged).

## 9. Dependency vulnerability warnings — not resolved

- `npm audit` (frontend): **16 findings — 15 moderate, 1 high** (`tar`), all transitive dev-tooling packages pulled in by `@angular/cli` / `@angular/build`; none are in the runtime bundle. No `npm audit fix` or upgrade was applied.
- Backend: NuGet `NU1903` — `Microsoft.Bcl.Cryptography` 10.0.2, known high-severity vulnerability (GHSA-jhxf-6qff-p2jg). This is the previously deferred finding; it is **not** remediated here.

## 10. Cleanup — [agent]

After verification the agent stopped only the Day13 API (PID 95150) and the Angular dev server (PID 94471 and its `npx` parent 94450), after checking the API DLL path and the dev server's working directory. It then removed only the dedicated temporary directory (with the throwaway database and credentials) after verifying the path. The unrelated process on port 5199, Docker, other databases and Azure were not touched. Nothing was committed, staged or pushed.
