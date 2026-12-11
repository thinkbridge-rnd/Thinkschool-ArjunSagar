# Azure Application Insights, Key Vault and an alert (Day 4 Task 6)

Traces, metrics and logs go to Application Insights through the Azure Monitor OpenTelemetry distro. The connection string is
read from Azure Key Vault at startup; it is never in a file, in Git, in a log or in an error message. Azure is **off by default**
(`Azure:Enabled=false`) and forced off in the test hosts, so CI and the tests need no Azure credentials and make no Azure calls.
Jaeger (Task 5) and the Serilog JSON console (Task 4) work exactly as before.

## Package and API (the assignment's names differ from the real ones)
There is no `Microsoft.Azure.Monitor.OpenTelemetry.AspNetCore` package and no `AddAzureMonitor()`. The real package is
`Azure.Monitor.OpenTelemetry.AspNetCore` and the registration is `services.AddOpenTelemetry().UseAzureMonitor(options => ...)`.

| Package | Version |
|---|---|
| `Azure.Monitor.OpenTelemetry.AspNetCore` | 1.6.0 |
| `Azure.Monitor.OpenTelemetry.Exporter` | 1.10.0 (explicit; the distro's own dependency is 1.8.3) |
| `Azure.Security.KeyVault.Secrets` | 4.12.0 |
| `Azure.Identity` | 1.21.0 |

The distro was built against OpenTelemetry 1.15.x; the app stays on 1.21.0. Restore, build, the test suites and real runs against Azure
showed no compatibility problem, so nothing was downgraded.

## Connection setup (`Extensions/AzureMonitorExtensions.cs`, called from `Program.cs` after `AddQuotesTracing`)
```csharp
var connectionString = ResolveConnectionString(AzureSettings.From(configuration), ReadFromKeyVault); // null when disabled
...
services.AddOpenTelemetry().WithLogging(l => l.AddProcessor(new RedactExceptionProcessor()));
services.AddOpenTelemetry().UseAzureMonitor(options =>
{
    options.ConnectionString = connectionString;      // from Key Vault, in memory only
    options.EnableLiveMetrics = false;
    options.DisableOfflineStorage = true;
    options.EnableTraceBasedLogsSampler = false;      // see "Logs" below
});

// Key Vault: one secret, explicit credential (never probed)
TokenCredential credential = settings.Credential switch {
    "AzureCli"        => new AzureCliCredential(new AzureCliCredentialOptions { TenantId = settings.TenantId }),
    "ManagedIdentity" => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned /* or a user-assigned client id */),
    _ => throw new InvalidOperationException("Azure:Credential must be 'AzureCli' or 'ManagedIdentity'.") };
return new SecretClient(vaultUri, credential).GetSecret(settings.SecretName).Value.Value;
```
If `Azure:Enabled=true` and Key Vault cannot be read (or the secret is blank or not a connection string) the app **fails to start** with a
sanitized message: it names the exception type and HTTP status only, never the exception message, the secret or an inner exception.

| Setting | appsettings.json | Development |
|---|---|---|
| `Azure:Enabled` | `false` | (set by environment) |
| `Azure:KeyVaultUri` | empty | (set by environment: `Azure__KeyVaultUri`) |
| `Azure:ConnectionStringSecretName` | `ApplicationInsights-ConnectionString` | |
| `Azure:Credential` | `ManagedIdentity` | `AzureCli` |
| `Azure:TenantId` | optional, pins the Azure CLI credential to the subscription's tenant | |

The API's Entra authentication settings are not touched (different tenant).

## One OpenTelemetry pipeline, no duplicates
- `AddQuotesTracing` skips its own ASP.NET Core and HttpClient instrumentation when Azure is enabled (the distro registers them), so no span is created twice.
- `StripSqlTextProcessor` is registered before the Azure exporter and the OTLP exporter, so SQL text is removed before **both** exporters.
- Logs: Serilog owns logging, so Microsoft.Extensions.Logging never calls the OpenTelemetry logger provider. `ForwardToOpenTelemetry` forwards every Serilog
  event to it (only when Azure registered one), once, without Serilog's console output changing. The `Microsoft.EntityFrameworkCore.Database.Command`
  category is excluded because its messages contain SQL text. `RedactExceptionProcessor` replaces an exception's message with a fixed text before export (type and stack trace are kept).
- `EnableTraceBasedLogsSampler=false`: with the default (true) only the startup logs reached Azure and every log written inside a request was dropped
  (observed in Application Insights). I did not establish why the distro's log filter dropped them. With it off, all logs are exported; a log whose
  trace was sampled out still carries its `operation_Id`.
- Sampling: the distro samples at about 5 traces per second by default. A burst of 9 requests lost 5 of them in one run; with one request per second all 9 arrived.

## Azure resources (Central India, subscription from the task, nothing deleted afterwards)
| Resource | Name | Notes |
|---|---|---|
| Resource group | `rg-quotesapi-task6` | tag `purpose=thinkschool-day4-task6` |
| Log Analytics workspace | `log-quotesapi-task6` | PerGB2018, 30 days retention, daily cap 0.5 GB |
| Application Insights | `appi-quotesapi-task6` | workspace-based |
| Key Vault | `kv-quotesapi-aafjv` | Standard, RBAC, soft delete 7 days; secret `ApplicationInsights-ConnectionString` |
| Action group | `ag-quotesapi-email` | one email receiver |
| Alert rule | `alert-post-quotes-slow` | see below |
| Budget | `budget-quotesapi-5usd` | $5 monthly, subscription scope, email at 80% and 100% of actual cost |

Resource providers registered: `Microsoft.Insights`, `Microsoft.OperationalInsights`, `Microsoft.KeyVault`, `Microsoft.AlertsManagement`.
Key Vault access: the signed-in user had *Key Vault Secrets Officer* only while the secret was written, and now has only *Key Vault Secrets User*.
A future managed identity needs only *Key Vault Secrets User*. No App Service or other paid infrastructure was created.

### Run it locally
```bash
export Azure__Enabled=true Azure__KeyVaultUri=https://kv-quotesapi-aafjv.vault.azure.net/   # needs `az login` in the subscription's tenant
export Azure__TenantId=<subscription tenant id>                                              # optional
ASPNETCORE_ENVIRONMENT=Development dotnet run
```

## KQL (Application Insights; `duration` is in **milliseconds**)
```kusto
// Slowest 10 requests in the last hour
requests
| where timestamp > ago(1h)
| top 10 by duration desc
| project timestamp, name, resultCode, duration, success, operation_Id

// One trace across requests, dependencies (custom + EF spans) and application logs
union requests, dependencies, traces
| where operation_Id == "<trace id>"
| order by timestamp asc
```

## Alert
`requests | where name == "POST /api/quotes/"`, **average of `duration` > 500** (ms), evaluated every 5 minutes over a 5-minute window,
severity 2, one failing period out of one, auto-mitigate on, email action group attached, enabled. Application Insights records the request name
as `POST /api/quotes/` (with a trailing slash), so that exact name is used. The saved rule was read back with `az monitor scheduled-query show`.
**The alert has not fired and no email was received;** no slow request was produced on purpose (the observed average for that request is about 12 ms).

## Verification against Azure (one local run, Development, Azure enabled, one request per second)
- Requests: 9 of 9 arrived (`POST /api/auth/login` x2, `POST /api/auth/refresh`, `POST /api/quotes/` x5, `GET /api/quotes/`), `cloud_RoleName` = `QuotesApi`.
- Dependencies: the custom `RefreshToken.Rotate` span and `UPDATE`/`SELECT`/`INSERT main` spans, nested exactly as in Jaeger; `data` is empty (no SQL text).
- Logs: 2 per request (e.g. "Refresh token rotated..." and "HTTP POST /api/auth/refresh responded 200") with the same `operation_Id` as the request.
  The Serilog top-level `TraceId` is that `operation_Id` (matched in Jaeger and the console output of the same request).
- Metrics: `customMetrics` received `http.server.request.duration`, `http.server.active_requests`, `http.client.*`.
- Duplicates: none (no repeated request/dependency ids, one request per `operation_Id`, no repeated log lines).
- Sensitive data: searches of requests, dependencies, traces, exceptions, events and metrics for the demo password, the refresh token, the access token, SQL keywords,
  EF command logs, `InstrumentationKey`, `Bearer` and `Authorization` found nothing. The `exceptions` table had no rows, so exception telemetry was not exercised in
  Azure; the redaction is covered by an automated test only.
- Jaeger with Azure enabled: the same 6-span trace, no duplicate HTTP span, no SQL tags.

## Cost (Central India list prices, USD)
Log Analytics ingestion: first 5 GB per month free, then $3.22/GB (a development run is a few KB). A 5-minute log-search alert: $1.50/month.
Key Vault operations: $0.03 per 10,000. Action group email: first 1,000/month free. Expected total: about $1.50-2 per month, covered by the trial credit.
Safeguards: 0.5 GB daily cap, 30-day workspace retention, the $5 budget, no App Service.

## Tests (`Quotes.Tests.Integration/Tracing/AzureMonitorTests.cs`, 3 tests, no Azure access)
1. Azure is off in the shipped `appsettings.json` and Key Vault is never read when off.
2. When enabled: the Key Vault secret is used; blank or invalid secrets and a failing reader fail fast with messages that contain no secret and no inner exception.
3. Forwarded logs reach the OpenTelemetry pipeline once, carry the request's trace id, omit EF command logs, and exceptions are redacted.
Not covered by automated tests (verified manually instead): the real Key Vault read and the Azure exporter.
