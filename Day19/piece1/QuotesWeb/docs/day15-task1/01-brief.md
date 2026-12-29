# Day 15 Task 1 — brief (verbatim)

## Task brief

Day 15 Task 1 — HttpClient + functional interceptors.

Return a plan only. Do not edit, copy, install, stage, commit, push or deploy before approval.

Inspect the repository, confirm branch day-15-task-1 and a clean working tree, and verify the completed Day14/piece2 baseline is present on main.

Architecture:
- Copy the complete committed Day14/piece2 into Day15/piece1.
- Keep backend and frontend independently runnable, with no cross-task dependencies.
- Verify and commit the unchanged baseline separately.
- Preserve earlier task folders, Angular version, dependencies, Signal Forms, existing functionality and responsive UI.

Phase 1 — Characterization test:
- Before changing any production frontend code, write and execute a characterization test against the actual QuotesApi using an isolated temporary database.
- Verify GET /api/quotes?page=1&size=10 returns a bare array of objects containing id, author and text.
- Verify a genuine 4xx ProblemDetails or ValidationProblemDetails response. POST /api/quotes with invalid author/text and a valid writer token is an existing candidate; inspect the exact contract.
- Assert actual status codes, response structure and field names.
- Do not rely solely on mocked responses.
- Record the passing characterization test before implementing interceptors. Stop at this checkpoint for approval.

Phase 2 — Functional interceptors:
- Use HttpInterceptorFn and withInterceptors with the existing HttpClient configuration.
- Centralize bearer-token attachment. Never leak tokens to external origins, overwrite explicitly supplied authorization headers, or attach tokens unnecessarily to login requests.
- Remove redundant manual authorization-header construction from the quote service.
- Preserve in-memory authentication and the existing stale-401 session protection from Day14 Task 2.
- Retry only eligible idempotent GET requests on transient failures, using bounded exponential backoff. Propose exact retryable status codes, delays and maximum attempts.
- Never retry POST, PUT, PATCH or DELETE. Do not retry ordinary validation, authentication, authorization or not-found errors.
- Preserve cancellation of both pending requests and retry timers when a request is superseded or the component is destroyed.
- Define a typed application error that safely handles ProblemDetails, ValidationProblemDetails, network errors and malformed or empty error bodies.
- Retain status and field-specific validation errors. Display friendly messages without exposing sensitive server details.
- Explain interceptor ordering so retry operates on the original HTTP errors before final error mapping.
- Update existing consumers so the new typed error does not break authentication, Signal Forms validation, detail 404 handling, pagination or Retry functionality.

Verification:
- Reuse existing tests and add focused coverage for authentication scope, retry timing, retry exhaustion, cancellation, non-retryable requests and error mapping.
- Verify loading, error, empty and friendly 4xx states against the real application.
- Run Angular tests and production build. Do not rerun backend suites unless necessary.
- Do not redesign the UI or introduce unnecessary dependencies.

Evidence:
- Preserve the brief, passing pre-implementation characterization test and first generated interceptor/error-mapping output under docs/day15-task1/.
- Record actual verification results, a genuine independent review finding and its correction, and what would break if the API contract changed.
- Generate ~/Desktop/Day15_Task1_Review.txt with the relevant source, tests, diff and evidence.

Report the proposed architecture, exact contract, characterization test approach, interceptor ordering, retry policy, affected consumers and verification plan. Stop for approval.

## Plan approval with corrections

I approve the plan with the following corrections:

1. Attach the bearer token only to protected requests currently used by our application, specifically POST /api/quotes. Public GETs and login/logout requests must not receive it. Validate the exact origin, normalized path and HTTP method. Never overwrite explicit authorization headers or attach tokens to external origins.

2. Keep the proposed session-counter approach to stale-401 protection. Associate the failing request with the session that actually authorized it, not an unrelated current session or an explicitly supplied foreign authorization header.

3. Approve two GET retries for status 0, 408, 429, 502, 503 and 504. Do not retry 500, ordinary 4xx responses or mutation requests. Respect valid Retry-After values within the proposed cap; do not retry earlier than instructed. Correct the maximum waiting-time estimate to account for Retry-After.

4. Keep typed error mapping defensive. Preserve the actual author/text validation messages and status without exposing raw server bodies, exception details or credentials.

5. Make characterization tests deterministic and repeatable against an isolated database. Ensure the created quote can reliably be found in the asserted list page. Capture the actual 4xx response rather than assuming its shape.

6. For later browser verification, use an actually reachable empty state rather than forcing impossible pagination. A genuine reader-account 403 is sufficient to demonstrate friendly 4xx handling; do not bypass frontend validation unnecessarily just to manufacture a browser 400.

Proceed with the baseline and characterization phase ONLY.

Copy all 265 tracked files from Day14/piece2 at ef668e0 into Day15/piece1. Verify paths, hashes and modes, then commit the identical baseline separately with this message:

Day 15 Task 1: Copy completed Signal Forms application as the HttpClient baseline

Next, write and run the real API characterization test before changing any production frontend code. Preserve the brief, test, redacted actual API responses and green execution output. Once the characterization test passes, commit that evidence separately with this message:

Day 15 Task 1: Characterize the existing Quotes API contract before interceptor migration

Use normal Git commit messages without AI attribution or co-author trailers.

Do not implement any interceptors, modify production code, upgrade dependencies, push or deploy yet. Stop after reporting the two commit SHAs, observed API contract and passing characterization results.
