# CI and code coverage (Day 5 Task 1)

The **active** workflow is `.github/workflows/ci.yml` at the repository root (GitHub only runs workflows there).
`QuotesApi/.github/workflows/ci.yml` is a reference copy for submission, identical apart from a header comment.
Both use `Day5/piece1/QuotesApi` as the working directory.

Tracing needs no setup in CI: exporting is off by default and the test hosts collect spans in memory, so no Jaeger or OTLP receiver is required and no telemetry is sent anywhere (see `TRACING.md`). Azure Monitor / Key Vault is also off by default (`Azure:Enabled=false`, forced off in the test hosts), so CI needs no Azure credentials and makes no Azure calls (see `AZURE.md`).

## Triggers
Push to any branch, and pull requests targeting `main`.

## Jobs (status check names: `test`, `integration-sqlserver`, `coverage`)
| Job | What it does |
|---|---|
| `test` | checkout, .NET 10, restore, build `--no-restore`, then unit tests and SQLite integration tests with `--no-build`, TRX logger and `--collect:"XPlat Code Coverage"`. Uploads artifacts `test-results`, `coverage-unit`, `coverage-sqlite`. |
| `integration-sqlserver` | Same integration suite against a real SQL Server 2022 Testcontainer (`TEST_DB_PROVIDER=SqlServer`), plus the provider guard that fails unless `ActiveProvider_MatchesTheRequestedProvider` passed. Uploads `test-results-sqlserver`, `coverage-sqlserver`. |
| `coverage` | Runs after both (even if they failed). Fails if either failed, downloads all three coverage artifacts (a missing one fails the download), merges them with ReportGenerator, and enforces the gate. Uploads `coverage-report` (Cobertura + HTML) even when the gate fails. |

Every `test`/upload step after the first uses `if: !cancelled()`, so a failing step never hides later steps, and the job
still ends red. Each run writes to its own directory (`TestResults/unit`, `sqlite`, `sqlserver`).

## How coverage is calculated
- Collector: `coverlet.collector` 6.0.4 (both test projects), configured by `coverage.runsettings`.
- Measured: the `QuotesApi` assembly only (`<Include>[QuotesApi]*`, and `-assemblyfilters:+QuotesApi` when merging). Test assemblies and NuGet packages are not measured.
- Merge: ReportGenerator 5.6.3, pinned in `.config/dotnet-tools.json` (`dotnet tool restore`). It combines the three reports line by line (a line is covered if any run covered it); percentages are **not** averaged.
- Gate: `scripts/check-coverage.sh 70 <merged Cobertura.xml> <run dirs...>` is a thin bash entry point for `scripts/check_coverage.py` (Python 3 standard library only; preinstalled on `ubuntu-latest`). Reports are parsed with `xml.etree.ElementTree`, so anything that is not well-formed XML is rejected, even if it contains valid-looking `<coverage>` tags. The threshold check is exact integer arithmetic, `lines-covered * 100 >= lines-valid * 70`, so exactly 70% passes and 69.99% fails. It also fails on a missing or empty report, a wrong root element, missing/non-integer/negative counts, `lines-valid` of 0, covered greater than valid (lines or branches), a `line-rate` that disagrees with the counts, and on a run directory that has no valid report.

## Exclusion (the only one)
`Migrations/**/*.cs` (`ExcludeByFile`): EF Core generated migrations, designers and model snapshots. They contain no
hand-written logic and only run incidentally when the schema is created. No application logic is excluded.

Measured figures are in `COVERAGE-TASK2.md` (Task 2), `LOGGING.md` (Task 4), `TRACING.md` (Task 5), `AZURE.md` (Task 6) and `docs/CONFIGURATION.md` (Task 7: configuration, precedence, secrets).

## Run it locally (from `Day5/piece1/QuotesApi`)
Works the same on macOS and Linux (bash/zsh); needs the .NET 10 SDK, Python 3 and Docker (for the SQL Server run).
The first command deletes old results so repeated runs can never merge stale reports.
```bash
rm -rf TestResults CoverageReport
dotnet tool restore

dotnet restore Quotes.Tests.Unit/Quotes.Tests.Unit.csproj
dotnet restore Quotes.Tests.Integration/Quotes.Tests.Integration.csproj
dotnet build Quotes.Tests.Unit/Quotes.Tests.Unit.csproj -c Release --no-restore
dotnet build Quotes.Tests.Integration/Quotes.Tests.Integration.csproj -c Release --no-restore

dotnet test Quotes.Tests.Unit/Quotes.Tests.Unit.csproj -c Release --no-build \
  --logger "trx;LogFileName=unit.trx" --collect "XPlat Code Coverage" \
  --settings coverage.runsettings --results-directory TestResults/unit

dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj -c Release --no-build \
  --logger "trx;LogFileName=api.trx" --collect "XPlat Code Coverage" \
  --settings coverage.runsettings --results-directory TestResults/sqlite

TEST_DB_PROVIDER=SqlServer dotnet test Quotes.Tests.Integration/Quotes.Tests.Integration.csproj -c Release --no-build \
  --logger "trx;LogFileName=api-sqlserver.trx" --collect "XPlat Code Coverage" \
  --settings coverage.runsettings --results-directory TestResults/sqlserver

for run in unit sqlite sqlserver; do
  mkdir -p "TestResults/coverage-$run"
  cp TestResults/$run/*/coverage.cobertura.xml "TestResults/coverage-$run/"
done

dotnet reportgenerator \
  -reports:"TestResults/coverage-*/coverage.cobertura.xml" \
  -targetdir:CoverageReport \
  -reporttypes:"Cobertura;HtmlInline_AzurePipelines;TextSummary" \
  -assemblyfilters:"+QuotesApi"

bash scripts/check-coverage.sh 70 CoverageReport/Cobertura.xml \
  TestResults/coverage-unit TestResults/coverage-sqlite TestResults/coverage-sqlserver
```
Open `CoverageReport/index.html` in a browser (`open` on macOS, `xdg-open` on Linux). Only the `TestResults/coverage-*`
copies are merged, never the raw `TestResults/<run>/` directories (coverlet also writes a duplicate copy of each report there).

## Branch protection
Making `test`, `integration-sqlserver` and `coverage` required status checks on `main` is a repository setting configured on GitHub, not in this code.
