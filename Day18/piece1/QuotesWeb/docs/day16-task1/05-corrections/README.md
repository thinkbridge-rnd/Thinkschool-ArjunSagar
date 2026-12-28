# Corrections to the agent's original output

C1–C3 were found by the agent's own tests and checks. **R1 is the independent review finding**, identified by the reviewer and
missed by the agent.

| # | Defect in the original output | Found by | Correction |
|---|---|---|---|
| C1 | Signing in from a quote link did not open the quote. `QuoteExplorer` read `route.firstChild.snapshot`, wrongly assuming the child `ActivatedRoute` already had its snapshot when the parent component is created. Entered directly at `/quotes/7` it threw `Cannot read properties of undefined (reading 'paramMap')`, so the user stayed on `/sign-in` and `GET /api/quotes/7` was never sent. | `app.routes.spec.ts`; failing output in `C1-before.txt` | `quote-explorer.ts` reads the `id` from the snapshot tree (`route.snapshot.firstChild`). |
| C2 | In-app navigation to `/quotes/` opened the "not a valid quote link" panel instead of the list, because `:id` matches an empty segment. No request was sent. | `app.routes.spec.ts`; same `C1-before.txt` | `app.routes.ts`: an empty id redirects to `/quotes`. |
| C3 | The sign-in page said "Sign in to view this quote" even when opened without a quote. | Looking at the automated screenshot | Neutral wording in `sign-in-page.html`. |
| **R1** | **Independent review.** Changing page did not cancel a quote that was still being opened. `leaveDetail()` acted only when `detailOpen()` was true, but while the lazy chunk loads from `/quotes` no detail is open yet. Next loaded page 2, then the late chunk moved the URL to `/quotes/3`. | The reviewer, reading `quote-explorer.ts`; reproduced in `R1-before.txt` | `leaveDetail()` aborts the pending navigation when no detail is open. Next and Previous both use it. |

`C1-before.txt` was recorded on the original production code. Its fifth failure ("after a sign-in whose chunk is still
loading") is C1 as well. Two mistakes in the new spec itself were fixed before that recording.

Files that differ from the snapshot: `quote-explorer.ts`, `app.routes.ts`, `sign-in-page.html`.

Wrong prediction, not a code defect: the agent assumed a renamed `id` would make the development build throw NG04008. The
test showed that it does not (see §7 of the log), and the test now asserts the observed behaviour.
