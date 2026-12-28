# Approval decisions and corrections (verbatim)

I approve the Day 16 Task 2 plan subject to the following decisions and corrections.

APPROVED DECISIONS

1. Provide QuotesStore at QuoteExplorer component scope. Keep only the persistent search and target-page preferences in the root QuoteListState service.

2. Preserve the existing quote creation event flow through App. Do not make QuoteCreate directly dependent on QuotesStore.

3. Preserve the existing loading skeleton and visual behaviour.

4. Omit Angular MCP server integration because it is not explicitly required by the exercise.

5. Do not introduce NgRx, SignalStore, additional dependencies, backend changes, deletion features or collection management.

REQUIRED CORRECTIONS

1. Encapsulate writable state properly. Remember that asReadonly() does not provide deep immutability. Expose readonly collections and appropriate readonly data types. Do not leak mutable internal references that consumers can use to bypass store methods. Avoid unnecessary deep-cloning or freezing infrastructure.

2. Keep the loaded page and its quotes consistent. Preserve the distinction between the requested target page and the last successfully loaded page. Ensure a failed page request and subsequent Retry use the correct target page.

3. Preserve the Day 16 Task 1 R1 navigation cancellation correction. Ensure detail navigation is cancelled when an actual page change is accepted, but ignored or rejected pagination actions do not unnecessarily close the detail panel. Test pending lazy detail navigation during both accepted and ignored pagination actions.

4. Describe switchMap cancellation accurately. Superseded observable subscriptions must not update the store, although the server may still finish processing a cancelled request.

5. Verify meaningful concurrent updates using controlled delayed responses:
   - Refresh superseding an existing list request.
   - Successful quote creation superseding an existing list request.
   - Multiple successful creation notifications close together.
   - Refresh or creation cancelling a pending retry timer.
   - Search changes during a pending request.
   - Component destruction cancelling requests and retries.
   - Navigation back to the explorer loading fresh data while preserving search and target page.

6. Preserve existing test assertions. Where tests directly mutate state that becomes private, replace that setup with realistic store operations or controlled HTTP responses. Record which tests were modified and why. Do not weaken existing regression coverage.

7. Avoid arbitrary numerical thresholds for adopting SignalStore or NgRx. Base the architecture decision on repeated state-management patterns, normalized entities, coordinated cross-feature updates, debugging requirements and maintenance complexity. Clearly distinguish SignalStore from NgRx Store. Do not claim that either automatically provides an audit trail.

8. Verify changed API response shapes, endpoint paths and identifier fields using controlled fixtures. Record actual observed consequences. Do not silently expand the scope into runtime schema validation or backend modifications.

9. Preserve genuine review findings and their attribution. Do not deliberately introduce a defect or fabricate independent review evidence.

EXECUTION

Phase 1 — Baseline

- Fetch remote main and confirm PR #31 is merged.
- Confirm main commit 0a894a3, or report any subsequent changes before proceeding.
- Confirm the clean working tree, expected Day16/piece1 tree and absent destination.
- Create branch day-16-task-2 from updated main.
- Copy the complete committed Day16/piece1 snapshot into Day16/piece2.
- Verify all 384 tracked files, paths, blob hashes and modes through identical tree hashes.
- Commit the unchanged baseline separately using:

Day 16 Task 2: Copy completed routing application as the state management baseline

Phase 2 — Implementation

- Implement the approved signal-based feature store.
- Preserve the original brief, approved plan and these corrections.
- Capture the original agent-generated store and relevant supporting production code before compilation, testing or corrections.
- Record SHA-256 hashes of the original snapshots.
- Preserve all earlier task folders and the backend.

Phase 3 — Verification

- Add focused store and integration tests.
- Run the complete Angular test suite and production build.
- Run the proposed mutation checks and existing browser regression suite.
- Verify loading, success, empty, error, retry and concurrent-update states against the real local API using an isolated temporary database.
- Verify actual API ordering and pagination after successful quote creation.
- Record actual results, failures, corrections and limitations.
- Do not rerun backend suites if the backend remains unchanged.
- Clean up temporary processes, databases and credentials without affecting unrelated processes.

EVIDENCE

Preserve the evidence under docs/day16-task2/.

Generate ~/Desktop/Day16_Task2_Review.txt containing the original brief, approved plan, corrections, original agent-generated code, final production source, tests, actual diff, architecture decision and verification evidence.

Provide precise instructions for the manual screenshots required to demonstrate the store and its actual behaviour.

Stop after implementation and automated verification for my independent review.

Do not stage or commit the final implementation, push, merge or deploy. Only the unchanged baseline commit is authorized.
