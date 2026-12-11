# Logging (Day 4 Task 4): Serilog with correlation IDs

- **Provider:** Serilog (`Serilog.AspNetCore` 10.0.0, `Serilog.Sinks.Console` 6.1.1) replaces the default provider. Code still uses `ILogger<T>`.
- **Structured only:** every call uses a message template with named properties (`"Created quote with ID {QuoteId}"`). `.editorconfig` makes
  the analyzer rule CA2254 an error, so an interpolated or concatenated log message fails the build.
- **Output:** JSON on the console (`Serilog.Formatting.Json.JsonFormatter`, `renderMessage: true`): each property is its own JSON field.
- **Correlation:** `Program.cs` pushes `TraceId = HttpContext.TraceIdentifier` into `LogContext` as the first middleware and awaits the rest of
  the pipeline inside the `using`, so request logging, exception handling, authentication, endpoints and EF Core all carry it.
  `Enrich.FromLogContext()` copies it onto each event. Note: Serilog's JSON also has a top-level `TraceId`/`SpanId` (the W3C `Activity`
  ids, used in ProblemDetails `traceId`); the application's correlation id is `Properties.TraceId` (e.g. `0HNQMJE6LR8NU:00000001`).
- **Request line:** `UseSerilogRequestLogging()` writes one `HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed} ms` per request.
  It is placed after the correlation middleware and before the exception handler, so a request that ends in an exception is still logged (as 500).
- **Levels** (`Serilog` section of appsettings): default Information; `Microsoft.AspNetCore` Warning; `Microsoft.EntityFrameworkCore` Warning.
  `appsettings.Development.json` alone sets `Microsoft.EntityFrameworkCore.Database.Command` to Debug, so SQL is logged only in Development.
  EF does not log parameter values (`@p='?'`), and sensitive-data logging is not enabled.
- **Never logged:** passwords, access/refresh tokens, hashes, signing keys, request bodies. Login failures log only the user id (null if unknown).
- **Added logs** (only where nothing was logged): login success / rejected login (`AuthEndpointExtensions`), refresh token rotated (`RefreshTokenService`).
- **Tests:** the application's Serilog setup reads any `ILogEventSink` from DI (`ReadFrom.Services`); the test host registers
  `CapturingLogSink` there, replacing the former `ILoggerProvider` capture (a provider would never be called once Serilog owns logging).

Results (Task 4): 140 unit + 215 API (SQLite) + 215 API (SQL Server) tests pass. Merged coverage: 714/715 lines (99.86%), 174/174 branches (100%).
