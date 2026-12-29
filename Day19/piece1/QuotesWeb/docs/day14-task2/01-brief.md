# Day 14 Task 2 — Signal Forms preview: agent brief

The instructions given to the coding agent (Claude Code), verbatim, in the order given.

## 1. Task and planning request

> Day 14 Task 2 — Signal Forms preview.
>
> Return an implementation plan only. Do not modify files, install dependencies, copy directories, start services, stage, commit, push or deploy yet.
>
> Inspect the current repository and confirm branch day-14-task-2, a clean working tree, and that the completed Day14/piece1 implementation is present in the committed baseline.
>
> Architecture:
> - Source: Day14/piece1.
> - Destination: Day14/piece2.
> - Copy both QuotesApi and QuotesWeb from the committed snapshot, independently of earlier task folders.
> - The unchanged baseline must be verified and committed separately before implementation.
> - Do not modify earlier task folders.
>
> Implementation requirements:
> - Rebuild the existing create-quote form using the genuine Angular 21 Signal Forms experimental API from @angular/forms/signals.
> - Inspect the installed Angular 21.2.28 declarations to verify the supported API. Do not upgrade Angular or guess method names.
> - Replace the create-quote form's Reactive Forms implementation with a typed signal model, schema-based validation and reactive field state.
> - Keep the existing sign-in form on Reactive Forms.
>
> Real API contract:
> - POST /api/quotes.
> - Request fields: author and text.
> - Both required after .NET-compatible whitespace trimming.
> - Maximum lengths: author 200, text 1000.
> - HTTP 201 returns id, author and text.
> - Preserve existing 400, 401, 403 and server-error handling, authentication and quotes.write authorization.
>
> Preserve all existing behaviour:
> - Validation messages and character counts.
> - Associated labels, aria-invalid, aria-describedby and first-invalid-field focus.
> - Submitting state and duplicate-submit prevention.
> - Draft preservation after failed submissions.
> - Success feedback and View created quote.
> - List refresh, search, pagination and detail selection.
> - Existing responsive dashboard, modal interactions and corrected long-text layout.
>
> Do not redesign the interface, change the backend, introduce new dependencies unnecessarily or retain two competing create-quote forms.
>
> Verification:
> - Adapt the existing create-quote tests to Signal Forms.
> - Explicitly verify pristine, dirty and touched states, required and length validators, error display, successful submission and failed submission.
> - Check reset behaviour, server-error clearing, accessibility and zoneless rendering.
> - Reuse existing regression coverage rather than creating excessive new tests.
> - Run the Angular suite, production build and a brief real API verification.
> - No backend test rerun unless a backend change is genuinely necessary.
>
> Evidence:
> - Preserve the brief and original generated form component and template before corrections under docs/day14-task2/.
> - Prepare a short verification log and comparison explaining where Signal Forms simplify our actual implementation and where the experimental API remains limited or less convenient.
> - Do not invent a review defect or claim complete parity without evidence.
> - Prepare a concise independent review package containing the changed code, tests and diff.
>
> First report your proposed architecture, supported Signal Forms APIs, migration approach, compatibility risks, changed files and verification plan. Stop for approval.

## 2. Plan approval with corrections

> I approve all four decisions and the proposed architecture, subject to these corrections:
>
> Preserve read-only quote fields during submission. Do not fall back to editable fields while silently ignoring changes. If Signal Forms readonly behaviour interferes with validation, use the existing explicit read-only binding.
>
> Preserve actual request cancellation on component destruction using the existing RxJS cancellation mechanism where appropriate. Do not merely ignore late responses.
>
> Make sure server-returned field errors are applied before moving focus to the first invalid field. Preserve accessible validation messages, field-specific error clearing and existing client validators.
>
> Preserve the existing submission lifecycle, including clearing stale success/error feedback on a new submission attempt, even if the form is invalid.
>
> Approve explicit novalidate and required accessibility semantics, provided they do not introduce duplicate validation errors or change the backend-compatible trimming rules.
>
> Include one failed submission through the actual browser form using the throwaway reader account to verify the 403 state. Keep the remaining tests brief, reuse existing coverage and avoid redundant testing.

The four approved decisions: (1) baseline copy first, committed separately; (2) explicit `novalidate`; (3) native
`required` semantics; (4) a temporary API and dev server on a scratchpad SQLite database with throwaway credentials.

## 3. Baseline

> Execute the unchanged baseline copy from committed HEAD 20879d4, Day14/piece1 into Day14/piece2. Verify all 256 tracked files, paths, hashes and file modes. Exclude ignored build artifacts and credentials.
>
> Stage only Day14/piece2 and commit the verified baseline […]

## 4. Implementation

> Baseline commit 0f274e8 is approved. Run npm ci using the existing lockfile and proceed with the approved Signal Forms migration and all corrections.
>
> Preserve the existing UI, functionality, authentication, accessibility and backend. Do not upgrade packages or introduce unnecessary dependencies.
>
> Save the original generated component and template before test-driven or review corrections. Reuse existing tests, add only necessary regression coverage, and complete the production build and brief real API/browser verification.
>
> Generate ~/Desktop/Day14_Task2_Review.txt containing the changed source, tests, diff, original agent output, verification log and Signal Forms versus Reactive Forms comparison.
>
> Keep the servers running for manual verification. Do not stage, commit, push or deploy the implementation. Stop for independent review.
