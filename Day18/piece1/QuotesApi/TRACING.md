# OpenTelemetry tracing (Day 4 Task 5)

Traces only. No metrics, no OpenTelemetry log export, no Application Insights. Serilog (Task 4) is unchanged.

## What is traced
| Span | Source |
|---|---|
| `POST /api/auth/refresh` (the HTTP request) | ASP.NET Core instrumentation |
| `RefreshToken.Rotate` | custom `ActivitySource` `QuotesApi` (`Telemetry.cs`, used in `RefreshTokenService.RotateAsync`) |
| `UPDATE main`, `SELECT main`, `INSERT main` (one per EF Core command) | EF Core instrumentation |
| outgoing HTTP calls | HttpClient instrumentation (registered; the app makes no outbound calls, so it produces nothing today) |

Packages: `OpenTelemetry.Extensions.Hosting` 1.21.0, `...Instrumentation.AspNetCore` 1.21.0, `...Instrumentation.Http` 1.21.0,
`...Exporter.OpenTelemetryProtocol` 1.21.0, `...Instrumentation.EntityFrameworkCore` **1.21.0-beta.2** (no stable release exists).
Tests only: `OpenTelemetry.Exporter.InMemory` 1.21.0.

## Setup (`Extensions/TracingExtensions.cs`, called from `Program.cs`)
```csharp
services.AddOpenTelemetry().WithTracing(tracing =>
{
    tracing
        .ConfigureResource(r => r.AddService(serviceName))       // "QuotesApi"
        .AddSource(Telemetry.SourceName)                          // the custom ActivitySource
        .AddAspNetCoreInstrumentation()
        .AddEntityFrameworkCoreInstrumentation()                  // parameter values stay off (default)
        .AddHttpClientInstrumentation()
        .AddProcessor(new StripSqlTextProcessor());               // SQL text never leaves the process
    if (export)                                                   // OpenTelemetry:ExportEnabled
        tracing.AddOtlpExporter(o => { /* config endpoint, unless an OTEL_EXPORTER_OTLP_* variable is set */ });
});
```
Custom span (`RefreshTokenService.RotateAsync`): `using var activity = Telemetry.Source.StartActivity("RefreshToken.Rotate");`
around the whole rotation, so it covers the transaction, every awaited EF call and the commit, and is disposed on every path.
Tags: `refresh.outcome` = `rotated` | `invalid` | `reuse_detected`, plus `user.id`, `refresh.family_id` and (reuse only) `refresh.revoked_count`.
Tokens, hashes and the signing key are never tagged. A thrown exception only sets the span status to Error (no message or stack).

## Configuration
| Setting | appsettings.json | Development |
|---|---|---|
| `OpenTelemetry:ServiceName` | `QuotesApi` | |
| `OpenTelemetry:ExportEnabled` | `false` | `true` |
| `OpenTelemetry:OtlpEndpoint` | `http://localhost:4317` | |

`OTEL_EXPORTER_OTLP_ENDPOINT` / `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` (and `OTEL_EXPORTER_OTLP_PROTOCOL`) override the file endpoint.
Any setting can be given as an environment variable (`OpenTelemetry__ExportEnabled=true`).

**SQL text:** this EF Core beta has no switch for it (its only options are `Filter`, `EnrichWithIDbCommand`, `SetDbQueryParameters`)
and emits a sanitized `db.statement`. `StripSqlTextProcessor` removes `db.statement` / `db.query.text` before export and renames the span to
`<SQL verb> <database>`. Parameter values (`SetDbQueryParameters`) stay off. Request bodies and headers are not collected.

**CI and tests:** nothing needs Jaeger. The test hosts force `ExportEnabled=false` (`QuotesApiFactory`) and collect spans in memory.
`TracingTests` proves a host stays silent even with `OpenTelemetry__ExportEnabled=true` and `OTEL_EXPORTER_OTLP_ENDPOINT` set.

## Local Jaeger (Apple silicon, `jaegertracing/jaeger:2.23.0` has an arm64 image)
```bash
lsof -nP -iTCP:16686 -iTCP:4317 -iTCP:4318 -sTCP:LISTEN   # must print nothing
docker run -d --name quotes-jaeger -p 127.0.0.1:16686:16686 -p 127.0.0.1:4317:4317 -p 127.0.0.1:4318:4318 jaegertracing/jaeger:2.23.0
# UI: http://localhost:16686        stop later: docker rm -f quotes-jaeger
```

## Verify with a real request
```bash
# from Day4/piece5/QuotesApi; throwaway database, Development environment (exports to localhost:4317)
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5304
export ConnectionStrings__DefaultConnection="Data Source=/tmp/otel-demo.db" Jwt__SigningKey="$(head -c 32 /dev/urandom | base64)"
export Seed__Email=demo@example.com Seed__Password='<choose one>' Seed__CanEditQuotes=true
dotnet run &
# log in, then POST /api/auth/refresh with {"refresh_token": "<from login>"}
```
Open `http://localhost:16686/trace/<trace id>`; the trace id is the top-level `TraceId` of any Serilog line of that request.

## Actual result (one real `POST /api/auth/refresh`, Development, SQLite)
Trace URL: `http://localhost:16686/trace/8e4e7f79a1cd6c0697aa416346200acd` (service `QuotesApi`, 6 spans)
```
POST /api/auth/refresh        28.781 ms
  RefreshToken.Rotate         26.171 ms  (+2.414 ms)  refresh.outcome=rotated user.id=1 refresh.family_id=<guid>
    UPDATE main                0.312 ms  (+17.855 ms)
    SELECT main                0.211 ms  (+21.717 ms)
    SELECT main                0.183 ms  (+25.436 ms)
    INSERT main                0.213 ms  (+27.040 ms)
```
Matching Serilog lines of the same request (top-level `TraceId` = trace id; `SpanId` = the Jaeger span that was active; `Properties.TraceId`
is the separate ASP.NET Core id `0HNQML89R4UG7:00000001`, shared by all lines):

| Log line | `SpanId` | Jaeger span |
|---|---|---|
| Executed DbCommand (UPDATE) | `e7db25d6872e1929` | UPDATE main |
| Executed DbCommand (SELECT) | `4f4947a882e5def3` | SELECT main |
| Executed DbCommand (SELECT) | `66a3d33e63d35f65` | SELECT main |
| Executed DbCommand (INSERT) | `8e240076fc2954df` | INSERT main |
| Refresh token rotated. FamilyId=... UserId=1 | `17b9dc117508c289` | RefreshToken.Rotate |
| HTTP "POST" "/api/auth/refresh" responded 200 in 28.0213 ms | `51b61a2e0c19f3d1` | POST /api/auth/refresh |

Endpoint override check: with `OpenTelemetry__OtlpEndpoint=http://127.0.0.1:1` (unreachable) and no OTEL variable, nothing reached Jaeger;
adding `OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:4317` made the `QuotesApi` service appear.

## Tests (`Quotes.Tests.Integration/Tracing/TracingTests.cs`, 3 tests, in-memory spans)
1. Refresh: request span, `RefreshToken.Rotate` (child of it, tags), every EF span nested under it, no SQL text or secret in any tag,
   Serilog's top-level `TraceId` equals the trace id (and differs from `Properties.TraceId`).
2. `invalid` and `reuse_detected` outcome tags match the rotation logic.
3. A test host never exports, even with export enabled and an OTLP endpoint in the environment.

Results and coverage: unit 140, SQLite 218, SQL Server 218 passed (baseline 140/215/215, +3 tests); merged line coverage 754/766 = 98.43%
(gate 70%), branches 194/214. Not covered by automated tests: the OTLP exporter registration (deliberately, tests must not export) and the
`catch` in `RotateAsync` (Error status on an exception).
