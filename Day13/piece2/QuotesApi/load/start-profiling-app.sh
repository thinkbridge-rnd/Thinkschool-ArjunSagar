#!/bin/zsh
# Starts the Release build of this application in local profiling mode on http://127.0.0.1:5198 (foreground; log to a file).
# usage: start-profiling-app.sh <database> <ef-command-log-level> <logfile>
#   e.g. start-profiling-app.sh QuotesPerformanceTask2 Warning /tmp/api.log     (Information logs EF's SQL; Warning keeps it off, as in the measured runs)
# Requires: the Release build (dotnet build -c Release) and a RUNNING SQL Server container on 127.0.0.1:1434.
# Environment:
#   QUOTES_SQL_CONTAINER  name of that container (default: quotes-n1-sql). Its MSSQL_SA_PASSWORD is read from the container's own
#                         environment at run time; it is never printed, logged or stored.
# The profiling startup guards still apply (database must be exactly QuotesPerformanceTask2, loopback host and port 1434, loopback --urls).
db="$1"; level="$2"; log="$3"
container="${QUOTES_SQL_CONTAINER:-quotes-n1-sql}"
pw="$(docker exec "$container" printenv MSSQL_SA_PASSWORD)"
cs="Server=tcp:127.0.0.1,1434;Database=${db};User Id=sa;Password=\"${pw//\"/\"\"}\";TrustServerCertificate=True"
cd "${0:A:h}/.."   # the application folder (this script lives in <app>/load)
exec env ASPNETCORE_ENVIRONMENT=Development Perf__Profiling=true Database__Provider=SqlServer Azure__Enabled=false OpenTelemetry__ExportEnabled=false \
 "ConnectionStrings__DefaultConnection=$cs" \
 "Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore.Database.Command=$level" \
 dotnet bin/Release/net10.0/QuotesApi.dll --urls http://127.0.0.1:5198 > "$log" 2>&1
