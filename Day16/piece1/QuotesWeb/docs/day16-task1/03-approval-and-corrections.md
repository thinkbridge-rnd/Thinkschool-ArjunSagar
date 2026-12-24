# Approval decisions and corrections (verbatim)

I approve the plan subject to the following decisions and corrections.

APPROVED DECISIONS

1. Protect /quotes/:id using the functional authentication guard. Accept the deliberate frontend UX change that anonymous users must sign in to view details. Keep the backend read endpoints public and document that the guard is not a backend security boundary.

2. Use the nested side-by-side routing architecture. Preserve the existing visual design, list state, responsive behavior, Signal Forms and creation dialog.

3. Continue using the existing thinkbridge-rnd/Thinkschool-ArjunSagar repository. Do not create or transfer repositories.

4. Approve installing @angular/router@21.2.28 inside Day16/piece1/QuotesWeb only. Do not upgrade other Angular packages or introduce unrelated dependencies.

REQUIRED CORRECTIONS

1. The final Day 15 baseline contains 250 Angular tests, not 249. Confirm the actual baseline count.

2. Restrict return URLs to recognized internal quote routes. Validate the parsed destination and reject external, malformed, protocol-relative and unexpected destinations, including sign-in redirect loops. Test encoded and backslash-based variants. Fall back safely to /quotes.

3. Handle authentication changes during pending navigation, lazy chunk loading, HTTP requests and retry timers. A sign-out or current-session 401 must not leave protected detail content visible or allow a pending navigation to reopen it. Preserve the existing stale-401 protection and unsaved quote draft.

4. Treat /quotes and /quotes/ as the list route. Verify that a missing parameter never produces an accidental detail request to /api/quotes/, which would return an array instead of a quote.

5. Approve canonical positive decimal IDs from 1 through 2147483647. Document that the frontend intentionally rejects some representations accepted by the backend, such as 01 and +1. Ensure valid-to-invalid navigation cancels previous requests and retry timers.

6. Verify the actual browser View Transition behavior between list and detail, including reduced motion and unsupported-browser fallback. Do not claim success solely because the router configuration includes withViewTransitions.

7. Verify actual consequences of a changed detail endpoint or renamed id field through controlled tests or fixtures. Do not change the real backend contract or speculate about exact UI behavior without evidence.

8. Confirm the temporary API used during planning has been stopped and its scratch database, credentials and other temporary artifacts have been cleaned up. Do not stop unrelated processes.

EXECUTION

Proceed with the following phases:

Phase 1 — Baseline

- Fetch the latest remote main and confirm PR #30 is merged.
- Confirm the expected Day15/piece1 tree, clean working tree and absent destination.
- Create branch day-16-task-1 from updated main.
- Copy the complete committed Day15/piece1 snapshot into Day16/piece1.
- Verify all 309 tracked files, paths, blob hashes and modes using the tree hash.
- Commit the unchanged baseline separately using:

Day 16 Task 1: Copy completed HttpClient application as the routing baseline

Use a normal Git commit message without AI attribution or co-author trailers.

Phase 2 — Implementation

- Install the approved router dependency.
- Implement the approved routing, lazy loading, guard, route parameter validation and View Transition architecture.
- Preserve the original brief and these approval corrections.
- Snapshot the original generated production code before compilation, testing or corrections, including route configuration, guards, detail route implementation and supporting files.
- Record SHA-256 hashes of the snapshots.
- Preserve existing backend and earlier task folders.

Phase 3 — Verification

- Add focused tests covering the approved requirements and edge cases.
- Run the full Angular test suite and production build.
- Verify actual lazy loading against the production build: the detail chunk must not load on the initial list page or during blocked unauthenticated navigation, and must load when authenticated detail navigation succeeds.
- Use a fresh isolated browser context with caching controlled for lazy-loading verification.
- Verify actual API calls, guard behavior, invalid and missing parameters, real 404 responses, cancellation, transitions, responsive layout and accessibility.
- Preserve the actual results and any genuine failures and corrections.
- Do not rerun backend suites unnecessarily if the backend remains unchanged.

EVIDENCE

Preserve the evidence under docs/day16-task1/.

Generate ~/Desktop/Day16_Task1_Review.txt containing the brief, original agent output, final production source, tests, actual diff, dependency changes and verification evidence.

Provide precise instructions for the manual screenshots I need to capture, particularly the guard redirect, successful guarded navigation, lazy chunk loading and invalid parameter handling.

Do not fabricate independent review findings or claim manual verification that has not occurred.

Stop after implementation and automated verification for my independent review. Do not stage or commit the final implementation, push, merge or deploy. Only the unchanged baseline commit is authorized.
