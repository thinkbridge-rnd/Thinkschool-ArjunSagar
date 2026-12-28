# Day 14 Task 1 — Reactive forms + accessibility: brief given to the agent

The three messages below are the task as given to the agent (Claude Code), in order. The first two are condensed only where they restate
repository paths; the requirement lists are kept as written. Earlier evidence (`../01-brief.md`, `../02-agent-output/`, `../03-verification-log.md`,
`../task-2/`) is untouched.

Real backend (self-contained copy): `Day14/piece1/QuotesApi` — `POST /api/quotes` (policy `can-edit-quotes`), `POST /api/auth/login`.

---

## Message 1 — task and planning request

Day 14 Task 1 — Reactive forms + accessibility. Previous completed task: Day13/piece2. New destination: Day14/piece1. Branch: day-14-task-1.
Return a concise implementation plan only. Inspect the repository, the committed backend and frontend and the actual POST /api/quotes implementation; verify
request fields, required values, length constraints, whitespace handling, validation responses, the successful response and authentication/authorization.

Mandatory architecture: copy the complete committed Day13/piece2 backend and frontend into Day14/piece1; preserve all functionality and evidence; verify and commit the
unchanged baseline separately; no cross-task runtime or source dependencies.

Proposed implementation: a standalone create-a-quote component using typed Angular Reactive Forms; validators matching the backend contract including whitespace
handling; the typed API service extended with the real POST; associated labels, accessible validation messages, aria-invalid and aria-describedby; focus moves to the
first invalid field on invalid submission; keyboard navigation and submission; empty, invalid, submitting, success and server-error states; prevent duplicate
submissions while pending; preserve entered values after failed submissions; define how successful creation updates the explorer without breaking pagination, search or
detail selection; preserve the white UI and responsive design.

Authentication: inspect the internal JWT and Entra mechanisms and the CanEditQuotes policy; propose the smallest secure integration; explain token handling, login
requirements, 401/403 behaviour and how it fits the upcoming interceptor task. No hardcoded tokens, exposed credentials, bypassed authorization or weakened backend security.

Verification: preserve existing tests; focused tests for validation, payloads, submission states, duplicate prevention, error handling and accessibility; actual keyboard
and screen-reader or axe verification; real backend with an isolated temporary database (subject to approval); preserve the original agent brief and the generated form
component/template before review corrections; concise verification log; do not manufacture bugs — independent review will identify genuine defects.

Report: repository status and baseline; exact POST contract; authentication; component structure; files and dependencies; verification plan; risks and decisions.
Do not edit, copy, install, start services, stage, commit, push or deploy. Stop after the plan.

## Message 2 — approval, corrections, baseline copy only

Approved: internal login with an in-memory access token (refresh token discarded); skip browser Entra/MSAL; add @angular/forms at a version compatible with the installed
Angular packages and axe-core as a devDependency; isolated temporary SQLite database with throwaway credentials; reload the current list page after creation preserving
search and detail state.

Corrections:
1. Provide a sign-out option and clear sensitive login fields appropriately.
2. Match .NET trimming semantics in frontend validators and payload normalization. Include whitespace boundary tests.
3. Prevent editing quote fields while submission is pending, without unnecessarily disrupting keyboard focus.
4. Preserve client validation errors when mapping server validation errors. Clear the relevant server error when its field changes.
5. Verify Reactive Forms state updates correctly under zoneless OnPush change detection. Tests must not hide rendering problems through forced detectChanges calls.
6. Provide a View created quote action after successful creation, since refreshing the current page may not display the new quote.
7. Verify how the existing Development seeding mechanism supports users with different permissions. Do not modify backend code or directly insert users merely to simplify testing.
8. Store new evidence under docs/day14-task1/. Preserve all previous evidence.
9. Require keyboard verification and either VoiceOver or a real browser axe scan. Do not claim unperformed browser checks.

For now execute ONLY the baseline copy (git archive of the committed Day13/piece2 into Day14/piece1, verify paths/hashes/modes, nothing outside Day14/piece1); stop so the
baseline can be committed separately through VS Code.

## Message 3 — implement

Baseline committed. Verify the clean working tree and baseline commit, then proceed with the approved implementation and all nine corrections. Preserve the original agent
output before review corrections, complete the automated tests and real API verification, and keep the servers running for manual accessibility checks.
Generate Day14_Task1_Review.txt on the Desktop containing the changed source code, tests, diff, original agent output and verification log for independent review.
Do not stage, commit, push or deploy.
