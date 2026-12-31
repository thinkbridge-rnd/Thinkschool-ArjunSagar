# Task 2 — Brief given to the agent (verbatim)

Day 13 Task 2 — "A real component from a spec". The three messages below are exactly as given to the agent (Claude Code), in order. Nothing is summarized or edited. Task 1 evidence is kept separately in `../01-brief.md`, `../02-agent-output/` and `../03-verification-log.md`.

Real backend (self-contained copy in this folder): `Day13/piece2/QuotesApi` — `GET /api/quotes?page&size` and `GET /api/quotes/{id}`; both public, JSON `{ id, author, text }`.

---

## Message 1 — task and planning request

We are starting Day 13 Task 2 — A real component from a spec.

Repository: ~/Thinkschool-ArjunSagar

Previous completed task: Day13/piece1

New destination: Day13/piece2

Return a concise implementation plan only. Do not implement anything yet.

Inspect the following:

- Current branch, working tree, local main and remote main.
- Actual committed Day13/piece1 backend and frontend.
- Existing quote list component, API service, model, tests and request lifecycle.
- Actual GET /api/quotes and GET /api/quotes/{id} endpoint implementations, including response fields, authentication requirements, status codes and soft-delete behavior.

Mandatory architecture:

Copy the complete committed Day13/piece1 application into Day13/piece2, including both QuotesApi and QuotesWeb. Preserve every existing feature. No cross-task source, build, configuration or runtime dependencies. The unchanged baseline must be committed separately before implementing changes.

Proposed implementation:

- Extend the existing Quotes Explorer with an accessible, selectable quote list and an inline standalone quote-detail component.
- Fetch actual quote details through GET /api/quotes/{id}, rather than simply displaying the existing list object.
- Extend QuotesApiService with a strongly typed detail method.
- Use inject() for dependencies and signals for selected ID, detail data, loading and error states. No any.
- Keep list and detail request states independent.
- Use switchMap and appropriate lifecycle cleanup to prevent stale responses when switching selections rapidly.
- Define what happens when the selected quote changes, the panel closes, search changes, pagination changes or the list refreshes.
- Handle loading, success, missing/deleted quote, network error, Retry and empty selection.
- Preserve the existing white UI, colour palette, responsive layout and accessibility standards.
- No routing, authentication UI, new dependencies or unnecessary backend changes.

Verification plan:

- Preserve existing tests and add focused tests for the new functionality.
- Exercise list and detail loading/error/empty states.
- Verify rapid selection A → B cannot display stale details from A.
- Verify closing the detail panel cancels or safely ignores pending requests.
- Verify list and detail requests can interleave without corrupting each other's state.
- Test the real API using one isolated temporary SQLite database, subject to approval.
- Preserve the actual agent brief, original generated component and service output, and a concise verification log in task-specific evidence files.
- Preserve Task 1 evidence separately.
- Do not manufacture bugs. Independent review will identify genuine defects.

Report:

1. Current repository status and committed baseline SHA.
2. Actual API contracts.
3. Proposed component structure and UI behavior.
4. Signal ownership and request lifecycle.
5. Exact files to add or modify.
6. Focused test and manual verification plan.
7. Any risks, assumptions or approvals required.

Do not edit, copy, install, create resources, commit, push or deploy until the plan is approved.

---

## Message 2 — plan approval with corrections, and baseline-copy instruction

The plan is approved, subject to the following corrections for the subsequent implementation:

1. Handle focus restoration when the originating card button no longer exists because of filtering, refresh or deletion. Use a sensible accessible fallback.
2. Account for toObservable signal stabilization timing. Verify that switching selections, Retry and Refresh cannot display stale detail data or request an outdated ID.
3. Provide appropriate accessible announcements for loading and error states, an accessible name for the detail region, and scoped Escape handling.
4. Preserve the existing white UI, independent list/detail state and all Task 1 functionality.
5. Do not introduce any backend changes, Azure changes, deployment changes, new dependencies or unrelated improvements.

The proposed isolated temporary SQLite database, npm ci and local verification environment are approved for the later implementation phase.

For now, execute ONLY the baseline copy:

- Reconfirm the clean branch and baseline commit 2e898926e4882b7134f63927bc28f202e2f1ddc2.
- Copy the committed Day13/piece1 snapshot into Day13/piece2 using git archive.
- Verify all 203 files against the committed baseline, including paths, content hashes and file modes.
- Confirm that no existing files outside Day13/piece2 have changed.
- Report the verification results and git status.

Do not implement the feature, install dependencies, start servers, stage, commit or push yet. Stop after baseline verification so I can commit the unchanged snapshot separately.

---

## Message 3 — implementation brief (issued after the baseline was committed as 06b8f62)

The unchanged baseline has been committed separately. Proceed with the approved Day 13 Task 2 implementation.

Implement the quote detail feature according to the reviewed plan, including all four corrections concerning focus restoration, signal stabilization and request timing, accessibility, and preservation of existing functionality.

Follow these phases:

1. Implement the production component, template, styling and typed API service changes. Preserve the existing white UI and all Task 1 functionality. Keep list and detail state independent.
2. Capture the original generated component and service implementation in docs/task-2/02-agent-output before any subsequent review-driven corrections.
3. Implement the focused automated tests from the approved plan, including cancellation, stale responses, Retry, Refresh, selection changes, focus restoration and list/detail interleaving.
4. Run the automated tests, planned mutation checks, production build and approved backend verification. Restore all temporarily mutated source code and confirm the final implementation passes.
5. Start the copied piece2 backend and frontend using the approved isolated temporary SQLite environment. Seed meaningful sample quotes through the actual API and verify the real list and detail endpoint contracts.
6. Prepare the manual browser verification steps for me. Keep the isolated servers running for these checks and report their PIDs, ports and database isolation.

Preserve the original brief verbatim in docs/task-2/01-brief.md and maintain an evidence-based verification log. Distinguish automated results, actual API observations and pending manual browser checks.

Do not manufacture a bug to satisfy the assignment. We will independently review the generated implementation and identify genuine issues before making review-driven corrections.

Do not modify the backend, previous task folders, root CI, dependencies or Azure infrastructure. No deployment, persistent database changes, Docker operations, staging, commits or pushes.

Stop after implementation and automated verification, with the local application ready for my manual browser checks. Report the changed files, implementation decisions, actual test results, warnings, API observations and any deviations from the approved plan.
