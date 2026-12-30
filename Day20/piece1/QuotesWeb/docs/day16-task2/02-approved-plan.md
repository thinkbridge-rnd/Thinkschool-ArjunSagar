<!-- The plan the agent returned, verbatim. The corrections in 03 take precedence (for example, over its numeric thresholds). -->

# Day 16 Task 2: plan (nothing implemented)

The baseline is ready. No tracked files changed. I ran the existing test suite and probed the API from a scratch copy, which I have since stopped and deleted. Four decisions for you are at the end.

## 1. Baseline

| Check | Result |
|---|---|
| Task 1 | Merged as PR #31; GitHub `main` = `0a894a3` |
| `Day16/piece1` | Tree `05e59cb4…` on GitHub `main` and locally (384 files) |
| Working tree | Clean, on `day-16-task-1` |
| `Day16/piece2`, branch `day-16-task-2` | Don't exist |
| Angular tests | **405 of 405**, run now |

I'd fetch, branch from the updated `main`, and copy with `git read-tree`. The new folder must have the same tree hash before I commit it alone.

## 2. How it works today

| State | Owner now | Plan |
|---|---|---|
| `quotes`, `page`, `status`, `errorMessage` (writable, public) | `QuoteExplorer` | **Move to store** |
| `filteredQuotes`, `matchCount`, `hasSearch`, `canGoPrevious/Next`, `view` (computed) | `QuoteExplorer` | **Move to store** |
| Request stream (`Subject` + `switchMap`) | `QuoteExplorer` | **Move to store** |
| `targetPage`, `searchTerm` (writable, public) | `QuoteListState`, root | Keep, but make read-only outside |
| Open quote, panel focus, tab title | `QuoteExplorer`, from the URL | Stay |
| Single quote and its request | `QuoteDetail` | Stay |
| Draft, submit status | `QuoteCreate` | Stay |
| Session | `AuthService` | Stay |

- **Lifetimes:** the explorer is destroyed on `/sign-in`; the shell, create dialog and root services are not.
- **After creating a quote:** `created` event → `App` → `explorer()?.reloadAfterCreate()` → the target page is requested again.
- **Weakness today:** any component can write to `quotes` or `status`, and three tests do. Nothing prevents a contradictory state such as success with an error message.

## 3. API contract
I confirmed this in the source and against the running API.

| Request | Actual result |
|---|---|
| `GET /api/quotes?page=1&size=10` | 200, public, bare array of `{id, author, text}`, **no total** |
| Empty database, or a page past the end | 200 `[]` |
| Order | By `id` ascending |
| `page=0`, `size=0`, `size=101` | 400 with `errors.page` or `errors.size` |
| `GET /api/quotes/{id}` | 200, or 404 if missing or soft-deleted |
| `POST /api/quotes` | 201 `{id, author, text}`, trimmed, with a `Location` header; 400 invalid; 401 anonymous; 403 without write permission (from source) |

Three facts shape the store:
- **A new quote goes last.** With 10 quotes, "AAA first alphabetically" became id 11 on **page 2**. Appending it to page 1 would be wrong.
- **A full page doesn't prove there is a next page.** With exactly 10 quotes, page 2 is `[]`.
- **Deletes shift pages.** After deleting quote 3, quote 11 moved from page 2 to page 1.

## 4. Proposed store

```ts
@Injectable()                                   // provided by QuoteExplorer, not root
export class QuotesStore {
  // private writable
  #loaded  = signal<{ page: number; quotes: readonly Quote[] }>({ page: 1, quotes: [] });
  #request = signal<{ kind: 'loading' } | { kind: 'done' } | { kind: 'failed'; message: string }>({ kind: 'loading' });

  // public, read-only
  quotes, page, targetPage, searchTerm, status, errorMessage
  filteredQuotes, matchCount, hasSearch, view, canGoPrevious, canGoNext

  load()                 // requests the target page: first load, Retry, Refresh, after a creation
  nextPage() / previousPage()
  search(term) / clearSearch()
}
```

- **Fewer contradictory states:** `#request` holds either a status or a failure, so an error message can only exist with a failure. Page and quotes are replaced together.
- **Components only call methods.** The template reads `store.…`, and the explorer keeps no copies.

### Scope: provided by `QuoteExplorer`

| Scope | Verdict |
|---|---|
| **Explorer component** | **Recommended.** Leaving the page destroys the store, which cancels its request and retry timer. Returning always loads fresh data. |
| Root | Requests would outlive the page, and creating a quote elsewhere could load an invisible list. It would need manual start/stop calls. |
| Route providers | Not destroyed on leaving by default, and `App` can't inject them |

`QuoteListState` stays in root with only page and search, because they must survive the sign-in detour.

### After creating a quote
Keep the existing event flow, ending in `store.load()`. `QuoteCreate` stays unaware of the list, and nothing is requested when the list isn't on screen.

## 5. Concurrency

One request stream with `switchMap`: **the latest request wins**.

| Situation | Behaviour |
|---|---|
| Rapid Next clicks | The first click sets loading at once, so the second is ignored until it finishes |
| Older response arrives late | Can't happen: its request was cancelled |
| Refresh during a request | Cancels it, including a retry timer, and asks again now |
| Search during loading | No request; the filter applies when the data arrives |
| Creation during a list request | **Must ask again**, since the pending response may predate the new quote |
| Several creations close together | Each one replaces the previous reload; the last sees them all |
| Failed refresh | Error view; the old quotes stay in memory but hidden; Retry repeats the same page |
| Leaving and returning | Cancelled on leaving; same page and search reloaded on return |

- **Duplicate requests:** Refresh during loading sends a second request on purpose, because the first may be waiting up to 4 s to retry.
- **R1 is preserved:** the explorer still calls `leaveDetail()` before changing page. Navigation stays out of the store.

## 6. Files
All under `Day16/piece2/QuotesWeb`. No dependencies, UI redesign or backend changes.

- **New:** `quotes/quotes.store.ts`, `quotes.store.spec.ts`, `scripts/state/` (browser check), `docs/day16-task2/`.
- **Changed:** `quote-explorer.ts`, `.html` and `.spec.ts`, `quote-list-state.ts`, `contract-change.spec.ts`.
- **Expected unchanged:** `app.ts`, `quote-detail`, `quote-create`, auth, interceptors and routes.

The three tests that write directly to `quotes` will load data through HTTP or move to the store spec, with the same assertions.

## 7. Architecture decision (draft for your own wording)

| Option | Fit today |
|---|---|
| Component-local signals | Works, but mixes list rules with focus, routing and title code, and can't be tested without the DOM |
| **Signals + service** | **Best fit:** one feature, one owner, about six commands, one request stream |
| NgRx SignalStore | Adds a dependency and conventions to replace about 100 lines |
| NgRx Store | Actions, reducers and effects for one screen; more ceremony than state |

**Draft thresholds. Move to SignalStore when two or more are true:**
- Three or more feature stores repeat the same loading, error and paging code.
- One store passes roughly 10 state fields or 15 methods.
- You need normalized entities with updates and deletes applied in several places.

**Move to NgRx Store when any of these is true:**
- One event must update three or more independently owned features.
- You need a replayable history of actions for debugging or audit.
- Several teams change the same state and need an enforced event contract.

The numbers are judgment calls, not industry standards. The assignment asks for your own words, so I'll mark this as a draft and leave the final rule to you.

## 8. Risks

| Risk | Mitigation |
|---|---|
| The refactor silently changes behaviour | Keep existing assertions; list every test edited |
| Store is destroyed while a request is pending | Test that both the request and the retry timer stop |
| TypeScript types don't check real responses | Test changed shapes (below) |
| "Signals" hiding stale async results | Delayed-response tests, plus mutation checks |

## 9. Verification

- **Store tests (no DOM):** loading, success, empty versus no matches, error and Retry, paging limits, search, every row in §5, and destruction.
- **Mutation checks:** replace `switchMap` with `mergeMap`, append the created quote, and move the store to root. A test must fail each time.
- **Regression:** the full Angular suite and production build once complete, plus the existing 68-check browser script.
- **Real browser and API, temporary database:** the empty library, a real creation landing on page 2, and delayed responses that show an old list never replacing a newer one.
- **Contract changes by fixture:** an envelope such as `{items, total}`, a moved endpoint, and a renamed `id`. My guess is that an envelope breaks list rendering, but I'll record what happens. If it's bad, I'll propose a fix to you instead of adding one quietly.

Backend suites won't be rerun while its tree hash is unchanged.

## 10. Evidence
Evidence goes in `docs/day16-task2/`: brief, approved plan and corrections, store snapshot with hashes taken before the first compile, log, architecture decision and screenshots. `~/Desktop/Day16_Task2_Review.txt` consolidates it.

The exercise asks for one bug or wrong assumption you caught. I'll record only genuine ones, and keep mine separate from yours.

## Decisions for you

1. **Scope:** store provided by `QuoteExplorer`, with only page and search in root. I recommend this.
2. **Creation:** keep the event flow through `App`. I recommend this.
3. **Refresh:** keep today's loading skeleton, rather than showing old quotes while refreshing. I recommend no visual change.
4. **Angular MCP server:** the page lists it under "What this builds", but the exercise doesn't ask for it. I'd leave it out unless your mentor expects it.

Do you approve this plan, including creating branch `day-16-task-2` and committing only the unchanged `Day16/piece2` baseline copy locally, with the implementation left uncommitted for your review and nothing pushed?
