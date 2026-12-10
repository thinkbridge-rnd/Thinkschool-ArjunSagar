# Test results (before bug fixes)

Command: `dotnet test` in `OrdersApi.Tests/` (net10.0, xUnit). Run: 2026-12-08.

**Total: 4 — Passed: 0, Failed: 4, Skipped: 0.**
All four failures come from the intentional defects in the order logic, not from test setup.

| # | Test | Result | Expected | Actual | Reason |
|---|------|--------|----------|--------|--------|
| 1 | `CreateOrderUnitTests.CreateOrder_ProcessesEveryRequestedItem` | FAIL | 2 order items (products 1 and 2) | 1 order item | Off-by-one: the item loop starts at `i = 1`, so the first requested item is skipped. |
| 2 | `CreateOrderUnitTests.CreateOrder_WithUnknownCustomer_ReturnsControlled404` | FAIL | A result with status 404 | `System.NullReferenceException` at `OrderEndpoints.cs:48` | When the customer is not found, the code runs `customer.Name` on a null `customer` while logging, before any 404 is returned. |
| 3 | `CreateOrderUnitTests.CreateOrder_WithUnknownSecondProduct_ReturnsControlled404` | FAIL | A result with status 404 | `System.NullReferenceException` at `OrderEndpoints.cs:90` | The missing product is second, so the loop reaches it. The code runs `product.Name` on a null `product` while logging. Putting it second keeps the off-by-one from hiding this. |
| 4 | `CreateOrderIntegrationTests.PostOrder_WithThreeValidProducts_PersistsAllItemsAndUpdatesStock` | FAIL | 3 persisted order items (`Assert.Equal(3, order.Items.Count)`, line 42) | 2 | Same off-by-one as #1. The `201 Created` assertion passed. The stock assertions were not reached, and product 1's stock would also fail because it is never decremented. |

## Notes
- Unit tests use `FakeOrderStore`, an in-memory `IOrderStore`. The integration test uses a temporary SQLite database through `WebApplicationFactory`.
- The integration test and its assertions are unchanged.
- `OrderController.cs` is preserved byte-for-byte (SHA-1 `828cb9fa58180b8ec76eeca0f8213a6ac0eea77b`) and excluded from compilation. The extracted logic lives in `OrderEndpoints.cs`.
