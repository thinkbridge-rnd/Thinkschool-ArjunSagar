# Test results (after refactor)

Command: `dotnet test` in `OrdersApi.Tests/` (net10.0, xUnit). Run: 2026-12-08.

**Total: 4 — Passed: 4, Failed: 0, Skipped: 0.**

| # | Test | Result |
|---|------|--------|
| 1 | `CreateOrderUnitTests.CreateOrder_ProcessesEveryRequestedItem` | Passed (15 ms) |
| 2 | `CreateOrderUnitTests.CreateOrder_WithUnknownCustomer_ReturnsControlled404` | Passed (< 1 ms) |
| 3 | `CreateOrderUnitTests.CreateOrder_WithUnknownSecondProduct_ReturnsControlled404` | Passed (< 1 ms) |
| 4 | `CreateOrderIntegrationTests.PostOrder_WithThreeValidProducts_PersistsAllItemsAndUpdatesStock` | Passed (832 ms) |

## Notes
- No assertions were weakened and no tests were skipped. The integration test file is unchanged.
- The unit tests now call `OrderService.CreateOrderAsync` with `FakeOrderRepository`. The 404 assertions check `OrderResult.Error.StatusCode`, since the service no longer returns HTTP results.
- Smoke check against the running app (temporary database): an unknown customer returned a 404 `application/problem+json` body, and a valid two-item order returned 201.
- `OrderController.cs` and `original/OrderController.cs` are byte-identical (SHA-1 `828cb9fa58180b8ec76eeca0f8213a6ac0eea77b`).
