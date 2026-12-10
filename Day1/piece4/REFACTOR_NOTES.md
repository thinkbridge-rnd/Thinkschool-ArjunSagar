Refactoring Notes — OrderController

1. God Method
**Issue:** CreateOrder handles validation, pricing, database operations and HTTP responses in a single method.
**Consequence:** The code is difficult to understand, maintain and test.
**Fix:** Split the code into Controller, Service and Repository layers.

2. Direct Database Access
**Issue:** The controller directly uses ShopDbContext for database operations.
**Consequence:** The controller is tightly coupled to the database.
**Fix:** Move database operations into a repository and use dependency injection.

3. Empty Catch Blocks
**Issue:** There are four empty catch blocks that ignore exceptions.
**Consequence:** Errors go unnoticed and the application may return success even when an operation fails.
**Fix:** Remove unnecessary catches or catch specific exceptions, log them and rethrow.

4. Synchronous Database Calls
**Issue:** The async method uses synchronous calls like FirstOrDefault() and SaveChanges().
**Consequence:** These operations can block the request-processing thread.
**Fix:** Use asynchronous EF Core methods throughout.

5. Missing Cancellation Tokens
**Issue:** Database operations do not receive cancellation tokens.
**Consequence:** Processing may continue even after the client cancels the request.
**Fix:** Pass cancellation tokens from the controller to the service and repository.

6. Untyped and Inconsistent Responses
**Issue:** The method returns Task<object> with different response formats.
**Consequence:** Clients may struggle to handle responses consistently, and some errors may return HTTP 200.
**Fix:** Use strongly typed responses and a consistent error format.

7. Off-by-One Error
**Issue:** The order item loop starts at index 1 instead of 0.
**Consequence:** The first product is skipped, resulting in incorrect orders and totals.
**Fix:** Use a foreach loop to process every item.

8. Null Dereference
**Issue:** Customer and product properties are accessed even when the records do not exist.
**Consequence:** This causes runtime exceptions.
**Fix:** Check for null immediately after retrieving a record and return an appropriate error.

9. Excessive Nesting
**Issue:** The method contains several levels of nested if-else statements.
**Consequence:** The code becomes difficult to read and debug.
**Fix:** Use early returns and smaller methods.

10. Unnecessary Database Queries
**Issue:** Customer and product details are queried multiple times, including inside loops.
**Consequence:** This increases database workload and response time.
**Fix:** Reuse retrieved data and fetch products together wherever possible.

11. Hardcoded Values
**Issue:** Tax rates, discounts, shipping charges and status values are hardcoded.
**Consequence:** Business rules become difficult to update and maintain.
**Fix:** Use named constants, enums or configuration where appropriate.

12. Poor Transaction Handling
**Issue:** The transaction is not properly disposed of, exceptions are ignored and SaveChanges() is called repeatedly.
**Consequence:** Failed operations may leave the application in an inconsistent state or incorrectly report success.
**Fix:** Use a properly managed asynchronous transaction, group related database changes and return success only after the transaction commits.