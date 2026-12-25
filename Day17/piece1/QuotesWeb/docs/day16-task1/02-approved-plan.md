<!-- The plan the agent returned, verbatim. It predates the approval corrections in 03, which take precedence. -->

# Day 16 Task 1: plan (nothing implemented)

The baseline is ready. I changed nothing in the repo: the API probe and the router source inspection ran in my scratchpad. I need your decision on three points at the end.

## 1. Baseline

| Check | Result |
|---|---|
| Working tree | Clean, on `day-15-task-1` at `515922c` |
| Day 15 merged | Yes: PR #30, GitHub `main` = `770bb6b` |
| Merged content | `Day15/piece1` is tree `f57c6fd1…` both on GitHub `main` and locally (309 files) |
| Destination | `Day16` and remote branch `day-16-task-1` don't exist |
| Local `main` | **Stale** at `ef668e0`, so I would fetch and branch from the updated `origin/main` |

**Copy method:** use `git read-tree --prefix=Day16/piece1/` from the committed snapshot. The new folder must also have tree hash `f57c6fd1…`, which proves that paths, blobs and modes match. I'd commit that on its own.

## 2. API contract
I confirmed this in the source and against the running API on a throwaway SQLite database.

| Request | Actual result |
|---|---|
| `GET /api/quotes?page=1&size=10` | 200, bare array of `{id, author, text}`, public |
| `GET /api/quotes/1` | 200, one `{id, author, text}`, public (an invalid token still gets 200) |
| Nonexistent, soft-deleted, `0`, `-1`, `2147483647` | 404 problem+json |
| `2147483648`, `abc`, `1.5`, `1e0` | 404; the `{id:int}` route doesn't match |
| `01`, `+1`, `%201` | **200, returns quote 1** |
| `/api/quotes/` with an empty ID | **200, returns the list array** |

- **A 404 can't identify the cause:** deleted, nonexistent and malformed IDs look the same, so the UI can't claim that a quote was deleted.
- **An empty ID is dangerous:** it would return an array where a quote is expected, so validation must happen before the request.

## 3. Architecture

**Keep the list and detail side by side by nesting the detail route:**

```ts
{ path: '', pathMatch: 'full', redirectTo: 'quotes' },
{ path: 'quotes', component: QuoteExplorer, children: [
  { path: ':id', canActivate: [authGuard],
    loadComponent: () => import('./quotes/quote-detail').then(m => m.QuoteDetail) },
]},
{ path: 'sign-in', title: 'Sign in · Quotes Explorer', canActivate: [signedOutGuard],
  loadComponent: () => import('./auth/sign-in-page').then(m => m.SignInPage) },
{ path: '**', title: 'Page not found · Quotes Explorer', component: NotFound },
```

Providers: `provideRouter(routes, withComponentInputBinding(), withViewTransitions({ skipInitialTransition: true }))`, with no preloading.

- **App shell:** keeps the header, page heading and Add-quote dialog. The outlet replaces `<app-quote-explorer>`. The heading and Add button are hidden on `/sign-in` and not-found.
- **Drafts:** the dialog stays in the shell, so a half-written quote survives a trip to `/sign-in`.
- **Explorer:** gets a nested outlet in the existing detail column. It uses only `import type` for `QuoteDetail`, because a real import would defeat lazy loading.
- **Cards:** "View details" becomes a real link using `quote.id`.
- **List state:** a small in-memory service holds page and search, because redirecting to `/sign-in` destroys the explorer.

| Action | Behaviour |
|---|---|
| Search | Filters the current page and keeps the open detail |
| Next/Previous | Changes page and closes the detail, as today |
| Toolbar Refresh | Reloads the list and the open quote |
| Back/Forward | Moves between list and quotes, but not between list pages |
| Direct URL or browser reload on a detail | The session is lost, so it goes to sign-in and then back to that quote; the list restarts at page 1 |
| Close/Escape | Goes to `/quotes`; focus returns to the card, or the search box if the card is gone |

## 4. Guard and sign-in

- **`authGuard`:** returns `true`, or a `UrlTree` to `/sign-in?returnUrl=<state.url>`.
- **No download when blocked:** router 21.2.28 runs guards before `loadComponent`, so a blocked visitor shouldn't download the detail chunk. I'll verify this in the browser.
- **Return URL:** must start with a single `/`, resolve to the same origin and not be `/sign-in`. Anything else falls back to `/quotes`.
- **After sign-in:** navigation uses `replaceUrl`, so Back doesn't return to the sign-in page. The page reacts to `isSignedIn`, so signing in through the header dialog works too.
- **Sign-out or a 401 while a detail is open:** guards don't re-run by themselves, so the shell moves to `/quotes`. The Add-quote dialog and draft stay.
- **Element IDs:** the page needs its own `idPrefix`, because `signin` and `header-signin` are already used.

**Is `/quotes/:id` the right route to protect?** It fits the exercise, but anonymous visitors lose the detail view they have today. The API still serves that data publicly, so this is a UX gate and not a security boundary. A protected `/quotes/new` would match the API better, but it would mean restructuring the create dialog.

## 5. Route parameter

`parseQuoteId` accepts only `/^[1-9]\d*$/` with a value up to 2147483647. It is deliberately stricter than the API on `01` and `+1`, so each quote has one URL.

| Case | Result |
|---|---|
| Valid, exists | Quote shown |
| Missing (`/quotes/`) | List |
| Malformed, zero, negative, out of range | "Not a valid quote link", **no detail request** |
| Nonexistent or soft-deleted | API 404, then "no longer available" |
| ID changes, including rapidly | Same component; `switchMap` cancels the old request and its retry timer |
| Valid to invalid | Also cancels the pending request |

The guard runs first, so an anonymous visitor to `/quotes/abc` signs in before seeing the invalid-link message.

## 6. View Transition

- The detail panel gets a `view-transition-name`, with a short fade/slide of about 200 ms. The panel's existing fade-in is disabled where transitions are supported, to avoid animating twice.
- **Reduced motion:** needs its own CSS rule, because the existing `*` rule doesn't match `::view-transition-*` pseudo-elements.
- **Unsupported browsers:** Angular falls back to ordinary navigation.
- **Expected dev noise:** an interrupted transition can log an `AbortError` in development. I'll record it if it appears.

## 7. Dependency and files

**One new package: `@angular/router` 21.2.28.** It isn't installed, and its peer dependencies require exactly the 21.2.28 core, common and platform-browser you have. No Angular upgrade or backend change is needed.

Under `Day16/piece1/QuotesWeb`:

- **New:** `app.routes.ts`, `auth/auth.guard.ts`, `auth/return-url.ts`, `auth/sign-in-page.*`, `quotes/quote-id.ts`, `quotes/quote-list-state.ts`, `not-found.ts`, and specs.
- **Changed:** `package.json` and lockfile, `app.config.ts`, `app.*`, `quote-explorer.*`, `quote-detail.*`, `auth-control.html` (wording), `styles.css`, affected specs, and `scripts/layout-check.mjs` (selectors and sign-in).
- **Unchanged:** `QuotesApi`, the interceptors, `AuthService`, and Signal Forms logic.

## 8. Alternatives and risks

| Alternative | Why not |
|---|---|
| Separate full-page detail | Loses the side-by-side design and reloads the list on every return |
| Page and search in the URL | Shareable, but adds history entries and transitions for list changes; a good follow-up |
| Validating the ID in the guard | Mixes authentication with input validation |

| Risk | Mitigation |
|---|---|
| Accidental eager import of the detail | Check the build output and Network tab |
| Lazy chunk fails to load | Show a visible "couldn't open this page" message |
| Focus regressions, since routed components can't use output bindings | Focus tests for open, close, Back and sign-out |
| Router size against the 500 kB warning budget | Report before and after; don't raise the budget silently |

## 9. Verification

- **Automated:** guard pass/redirect, return-URL attacks (`//host`, `/\host`, absolute, `/sign-in` loop), an ID table asserting zero requests, 404, cancellation of requests and retry timers, Back/Forward, sign-out, and draft survival. Then the full Angular suite (249 tests at baseline) and a production build.
- **Mutation checks:** break the guard, the validation and the lazy import one at a time, and confirm that a check fails each time.
- **Real browser:** the production configuration against the real API on an isolated database. This covers a blocked visit with no detail chunk, then sign-in with the chunk loading once. It also covers direct URLs, a soft-deleted quote, throttled rapid navigation, transitions, reduced motion, the missing-API fallback, mobile layout and accessibility.
- **Backend suites:** not rerun, provided the backend tree hash is unchanged.

## 10. Evidence and submission

**Order of work:**
1. Baseline commit.
2. Implementation.
3. Snapshot with SHA-256 hashes, before any compile or test.
4. Verification.
5. Your independent review.
6. Reproduce, then fix, any genuine defect.

Evidence goes in `Day16/piece1/QuotesWeb/docs/day16-task1/`, with `Day16_Task1_Review.txt` on your Desktop. You take the manual screenshots. The submission links directly to each code file and screenshot.

**What breaks if the API changes** (to be confirmed for the log):
- **Detail endpoint moves:** the list works, but every detail shows "no longer available", which hides the real cause.
- **`id` is renamed:** cards link to an invalid ID and no detail request is sent. A direct URL still loads, but shows a blank quote number.
- **`id` becomes a GUID:** the validator rejects every quote.

## Decisions for you

1. **Protected route:** I recommend `/quotes/:id`, accepting that anonymous visitors lose the detail view.
2. **Layout:** I recommend the nested side-by-side route.
3. **Submission organisation:** the form asks for `thinkbridge-thinkschool`, but this repo is in `thinkbridge-rnd`, as your Day 14 submission was. Please confirm your mentor can open it. This doesn't block implementation.

Do you approve this plan, including creating branch `day-16-task-1`, committing the `Day16/piece1` baseline copy locally, and installing `@angular/router` 21.2.28 there, with no push until you say so?
