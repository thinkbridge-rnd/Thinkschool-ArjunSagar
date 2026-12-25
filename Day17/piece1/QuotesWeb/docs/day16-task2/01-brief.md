# Original task brief (verbatim)

Day 16 Task 2 — State management, signals first.

Return a PLAN ONLY. Do not modify files, install dependencies, create branches, copy folders, stage, commit, push or deploy before approval.

### Assignment

Model a small feature's state using Angular signals and a service against the actual Week 1 Quotes API. Verify loading, error, empty and concurrent-update states. Explain when the application should move to SignalStore or NgRx.

### Repository and baseline

- Repository: thinkbridge-rnd/Thinkschool-ArjunSagar.
- Verify that Day16/piece1 is fully committed and merged into main.
- Inspect the current branch, working tree and latest remote main.
- Proposed branch: day-16-task-2.
- Proposed destination: Day16/piece2.
- Plan to copy the complete committed Day16/piece1 snapshot into Day16/piece2.
- Verify identical tracked paths, blob hashes and file modes before committing the unchanged baseline separately.
- Confirm the actual baseline Angular test count. Expected count is 405.
- Preserve all earlier task folders.
- Stop and report if the working tree is dirty, the previous task is not merged or the destination already exists.

### Inspect the existing implementation

Inspect the current quote explorer, quote API service, quote creation component, detail component, routing configuration, authentication service and HTTP interceptors.

Identify:

- Existing writable and computed signals.
- Current ownership of list state, search, pagination, loading and errors.
- How quote creation triggers list refresh.
- How requests, retries and cancellation are currently coordinated.
- Component and service lifetimes.
- State that should remain component-local.

Do not assume the current architecture without inspecting the source.

### Actual API contract

Confirm the following endpoints against the real backend:

- GET /api/quotes?page=1&size=10
- GET /api/quotes/{id}
- POST /api/quotes

Confirm the actual response shapes, numeric id field, author and text fields, pagination constraints, ordering, soft-delete behavior, creation response and authorization requirements.

Account for the fact that the list endpoint returns a bare array without total-count metadata.

### Proposed feature

Extract the quote-list feature state into a dedicated injectable signal-based QuotesStore service.

Evaluate the appropriate service scope rather than automatically making all state application-wide.

The proposed store should manage:

- Quotes.
- Search state.
- Current and requested page, where appropriate.
- Loading and error states.
- Derived filtered quotes.
- Empty-state information.
- Pagination availability.
- Refresh and request coordination.

Use private writable signals, public readonly signals and computed signals where appropriate.

Expose clear methods for state changes. Components should not directly mutate internal store state or maintain duplicate copies of the same feature state.

Evaluate whether quote creation should notify the store through the existing event flow or directly invoke a store operation. Preserve the existing successful creation behavior.

Keep authentication state, form drafts and route-specific detail state with their existing owners unless moving them has a demonstrated benefit.

Do not introduce NgRx, SignalStore or another state management dependency for this task.

### Concurrent updates and consistency

Explain how the proposed store handles:

- Rapid successive page requests.
- Older responses arriving after newer requests.
- Refresh while another request is pending.
- Search changes during loading.
- Successful quote creation during an existing list request.
- Multiple successful quote creations close together.
- Failed refresh and retry behavior.
- Component destruction and service lifetime.
- Navigation away from and back to the quote feature.

Preserve cancellation of superseded requests and retry timers.

Avoid duplicate requests, stale state overwrites and inconsistent loading indicators.

Do not blindly append a newly created quote to the currently displayed page. Account for actual server ordering, pagination and search behavior.

Preserve the pending-navigation cancellation correction from Day16/piece1.

### Existing functionality

Preserve:

- Nested routing and genuine lazy-loaded detail routes.
- Authentication guards and safe return URLs.
- Route parameter validation.
- View Transitions and reduced-motion behavior.
- Signal Forms and quote creation.
- Authentication and session isolation.
- Functional HTTP interceptors.
- GET-only bounded retry policy.
- Typed API errors.
- Search, pagination and refresh.
- Responsive layout and accessibility.
- Existing backend behavior.

Do not redesign the UI unnecessarily.

Do not add deletion, collection management, new backend endpoints, dependencies or unrelated features.

### Architecture decision

Compare:

1. Component-local signals.
2. Signals with an injectable feature service.
3. NgRx SignalStore.
4. NgRx Store.

Explain why signals plus a service are sufficient for this application today.

Propose practical thresholds for adopting SignalStore or NgRx based on actual state complexity, shared ownership, coordinated updates and debugging needs.

The final architecture judgment will be reviewed and expressed in my own words.

### Verification

Propose focused tests and real browser verification covering:

- Initial loading and successful population.
- Empty API response versus no search matches.
- API errors and successful retry.
- Search and pagination.
- Concurrent requests and stale-response prevention.
- Quote creation and list consistency.
- Navigation and service lifetime.
- Existing routing and authentication regression.
- Existing functionality regression.

Use controlled delayed responses to demonstrate meaningful concurrent-update behavior.

Verify actual consequences of changed API response shape, endpoint or identifier field using controlled tests or fixtures. Do not change the real backend contract.

Run the full Angular test suite and production build after implementation approval.

Use the actual local API with an isolated temporary database for real integration verification. Do not modify the existing database or deploy to Azure.

Do not rerun backend suites unnecessarily if the backend remains unchanged.

### Evidence and submission

Preserve under docs/day16-task2/:

- Original task brief.
- Approved plan and implementation corrections.
- Original agent-generated store service and relevant supporting code, captured before testing or corrections.
- Actual verification log.
- Genuine review findings and regression evidence.
- Architecture decision explaining when to adopt SignalStore or NgRx.
- Relevant browser verification evidence and manual screenshots.

Do not fabricate a review finding or deliberately introduce a defect to satisfy the assignment.

Generate a consolidated ~/Desktop/Day16_Task2_Review.txt containing relevant production source, original snapshots, tests, actual diff and verification evidence.

Exclude credentials, databases, build artifacts and unrelated files.

Return the proposed architecture, exact API contract, store state and methods, service scope, concurrency strategy, affected files, alternatives, risks and verification plan.

Stop for approval. Do not implement anything yet.

[Image #9]
