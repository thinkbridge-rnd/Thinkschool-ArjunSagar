#!/bin/zsh
# Builds and runs the temporary EF-vs-Dapper query/materialization harness (source kept as .txt so the web project does not compile it).
# usage: ./run-harness.sh        (run from any directory)
# Requires: dotnet SDK, docker, the Release build of this application (the harness references its QuotesApi.dll), a RUNNING SQL Server container.
# Environment (all optional):
#   QUOTES_SQL_CONTAINER  SQL Server container name (default: quotes-n1-sql); its MSSQL_SA_PASSWORD is read from the container at run time,
#                         passed to the harness only through the HARNESS_CS environment variable, and redacted from its output.
#   QUOTES_API_DLL        path to QuotesApi.dll (default: <app>/bin/Release/net10.0/QuotesApi.dll)
#   HARNESS_WORK          scratch folder for the built harness (default: a new folder under $TMPDIR)
# The Dapper statement is benchmark-tools/dapper-statement.sql, a copy of the DapperSql constant in Extensions/PerfDapperEndpoint.cs;
# the harness itself checks that EF generates the same statement before measuring.
TOOLS="${0:A:h}"
C="${QUOTES_SQL_CONTAINER:-quotes-n1-sql}"
DLL="${QUOTES_API_DLL:-$TOOLS/../bin/Release/net10.0/QuotesApi.dll}"
WORK="${HARNESS_WORK:-${TMPDIR:-/tmp}/quotes-harness-$(date +%Y%m%d-%H%M%S)}"; mkdir -p "$WORK"
cp "$TOOLS/Harness.csproj.txt" "$WORK/Harness.csproj"; cp "$TOOLS/Harness.Program.cs.txt" "$WORK/Program.cs"
dotnet build "$WORK/Harness.csproj" -c Release -p:QuotesApiDll="${DLL:A}" -nologo -v q || exit 1
pw="$(docker exec "$C" printenv MSSQL_SA_PASSWORD 2>/dev/null)" || pw=""
if [[ -z "$pw" ]]; then
  echo "run-harness.sh: could not read the SQL password from container '$C' (is it running?). Nothing was run." >&2
  exit 1
fi
export HARNESS_CS="Server=tcp:127.0.0.1,1434;Database=QuotesPerformanceTask2;User Id=sa;Password=\"${pw//\"/\"\"}\";TrustServerCertificate=True"
# Run the harness, keep its exit status, and redact the password with shell parameter expansion only (a builtin: the password is never
# an argument of any external command). Both the raw value and its connection-string-escaped form are redacted before anything is printed.
out="$(dotnet "$WORK/bin/Release/net10.0/Harness.dll" "$TOOLS/dapper-statement.sql" 2>&1)"; status=$?
esc="${pw//\"/\"\"}"
out="${out//"$esc"/<redacted>}"; out="${out//"$pw"/<redacted>}"
print -r -- "$out"
exit $status
