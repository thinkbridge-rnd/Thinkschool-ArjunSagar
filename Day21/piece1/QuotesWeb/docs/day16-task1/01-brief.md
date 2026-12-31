# Original task brief (verbatim)

Day 16 Task 1 — Routing, lazy loading and guards.

Return a PLAN ONLY. Do not modify files, install dependencies, create branches, copy folders, stage, commit, push or deploy before approval.

### Repository and baseline

- Repository: Thinkschool-ArjunSagar.
- Verify that Day15/piece1 is fully committed and merged into main.
- Inspect the current branch, working tree and main commit.
- Proposed branch: day-16-task-1.
- Proposed destination: Day16/piece1.
- Plan to copy the complete committed Day15/piece1 snapshot into Day16/piece1 and verify identical paths, blob hashes and file modes before committing the baseline separately.
- Preserve all earlier task folders.
- Stop and report if the working tree is dirty, the previous task is not merged, or the destination already exists.

### Actual API contract

Inspect and confirm the existing backend implementation rather than assuming its contract.

Expected endpoints:

- GET /api/quotes?page=1&size=10
- GET /api/quotes/{id}

The list returns a bare array of quotes. The detail endpoint returns a single quote containing id, author and text. The route parameter must correspond to the actual numeric id field.

Confirm valid ID constraints, missing quote behavior, soft-deleted quote behavior and actual authorization requirements.

### Routing architecture

Propose Angular standalone routing using provideRouter, RouterOutlet, RouterLink and functional route configuration.

Proposed routes:

- /quotes — quotes list
- /quotes/:id — quote detail
- /sign-in — sign-in
- Default redirect and appropriate unknown-route handling

Inspect the existing application shell, quote explorer, quote detail and sign-in components before deciding how to restructure them.

Preserve the existing visual design wherever practical. Do not unnecessarily redesign the application.

Explain how search, pagination, selected quote, refresh, browser back/forward navigation and direct URL navigation will behave after routing is introduced.

### Lazy loading

Use loadComponent with a genuine dynamic import for the detail route.

Ensure the detail component is not eagerly imported elsewhere, including by the list component or application shell.

Do not enable preloading that would invalidate the required lazy-loading demonstration.

Explain how to verify the actual lazy chunk through a production build and browser Network tab.

### Functional authentication guard

Use a CanActivateFn integrated with the existing AuthService.

The proposed protected route is /quotes/:id. Evaluate whether this is the most appropriate route for demonstrating authentication without unnecessary disruption of existing functionality.

Unauthenticated navigation should return a redirect UrlTree rather than performing an imperative navigation inside the guard.

Preserve the intended destination after successful sign-in, with safe internal return-URL handling.

Account for the existing in-memory authentication behavior, including direct navigation, page reload, sign-out and session changes.

Do not change backend authorization merely to demonstrate a frontend guard. Explain that Angular guards are not a backend security boundary.

### Route parameters

Read the actual quote id from the route.

Validate the parameter against the real API's supported ID range and format before making a request.

Handle:

- Valid existing ID
- Missing ID
- Invalid or malformed ID
- Zero and negative IDs
- Out-of-range IDs
- Valid but nonexistent ID
- Soft-deleted quote
- Navigation between different quote IDs without destroying the component
- Rapid navigation and stale responses

Preserve cancellation of superseded HTTP requests and retry timers.

Do not allow an invalid parameter to generate an unnecessary detail API request.

### View Transition

Use Angular's supported View Transition integration between the quotes list and quote detail routes.

Inspect the installed Angular version before choosing APIs.

Respect reduced-motion preferences and provide graceful behavior when the browser does not support View Transitions.

Do not add animation dependencies unnecessarily.

### Existing functionality

Preserve:

- Signal Forms and quote creation
- Authentication and session isolation
- Functional HTTP interceptors
- GET-only bounded retry policy
- Typed API errors
- Loading, error, empty and not-found states
- Search, pagination and refresh
- Responsive layout and accessibility
- Existing backend behavior

Do not upgrade Angular or modify the backend without an explicitly justified requirement.

If routing requires a new package, identify the exact package, compatible version and reason in the plan. Do not install it yet.

### Verification

Propose focused automated tests and real browser verification covering:

- Guard pass and redirect
- Successful sign-in and return navigation
- Valid, missing and invalid route parameters
- No HTTP request for invalid IDs
- Actual API 404 behavior
- Rapid route changes and cancellation
- Browser back/forward navigation
- Direct URL navigation
- Lazy detail chunk loading in the Network tab
- View Transition behavior and reduced-motion fallback
- Existing functionality regression

Run the full Angular suite and production build after implementation approval. Do not rerun backend suites unnecessarily if the backend remains unchanged.

### Evidence and submission

Plan to preserve the following under docs/day16-task1/:

- Original task brief and approved corrections
- Original agent-generated route configuration, guard and detail route implementation, captured before testing or corrections
- Actual verification log
- Independent review findings and corrections
- Browser verification evidence
- Manual screenshots

Do not fabricate a review finding. We will independently inspect the generated implementation and reproduce any genuine defect before fixing it.

The final verification log must explicitly explain what would break if the real API detail endpoint or id field changed.

Generate a consolidated Desktop review package containing the relevant production source, original snapshots, tests, diff and verification evidence.

The final submission must include direct GitHub links to supporting code and every screenshot, not just mention their filenames.

Return the proposed architecture, exact API contract, route configuration approach, guard behavior, parameter validation, affected files, dependency requirements, alternatives, risks and verification plan.

Stop for approval. Do not implement anything yet.
