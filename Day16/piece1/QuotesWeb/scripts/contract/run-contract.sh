#!/usr/bin/env bash
# Runs the Quotes API characterization test against the real QuotesApi next to this app, on a brand-new SQLite
# database in a private temp folder. Each run gets fresh throwaway credentials (a random JWT signing key and a
# random writer password) that exist only in this process's environment; the folder, database and API process are
# removed on exit. Usage: scripts/contract/run-contract.sh [transcript.json]   (CONTRACT_PORT overrides 5193)
#
# Everything that decides where data goes is set explicitly, so nothing is inherited from appsettings, the developer's
# user secrets (which hold Seed and Jwt values for this project) or the shell: SQLite on the temporary file, Azure
# (Key Vault, Application Insights) off, profiling mode off, OpenTelemetry export off. Environment variables take
# precedence over user secrets and appsettings in ASP.NET Core. (Safety correction after independent review, R2.)
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
api_dir="$(cd "$here/../../../QuotesApi" && pwd)"
port="${CONTRACT_PORT:-5193}"
transcript="${1:-}"

if lsof -nP -iTCP:"$port" -sTCP:LISTEN >/dev/null 2>&1; then
  echo "Port $port is already in use; stop that process or set CONTRACT_PORT." >&2
  exit 1
fi

work="$(mktemp -d)"
chmod 700 "$work"
api_pid=""
cleanup() {
  if [[ -n "$api_pid" ]] && kill -0 "$api_pid" 2>/dev/null; then
    kill "$api_pid" 2>/dev/null || true
    wait "$api_pid" 2>/dev/null || true
  fi
  rm -rf "$work"
}
trap cleanup EXIT

dotnet build "$api_dir/QuotesApi.csproj" -nologo -v q >/dev/null

writer_password="$(openssl rand -base64 24 | tr -d '/+=')Aa1!"
(
  cd "$api_dir"
  ASPNETCORE_ENVIRONMENT=Development \
  ASPNETCORE_URLS="http://localhost:$port" \
  ConnectionStrings__DefaultConnection="Data Source=$work/contract.db" \
  Database__Provider=Sqlite \
  Azure__Enabled=false \
  Perf__Profiling=false \
  Jwt__SigningKey="$(openssl rand -base64 32)" \
  OpenTelemetry__ExportEnabled=false \
  Seed__Email=contract-writer@example.test \
  Seed__Password="$writer_password" \
  Seed__CanEditQuotes=true \
    exec dotnet bin/Debug/net10.0/QuotesApi.dll >"$work/api.log" 2>&1
) &
api_pid=$!

for _ in $(seq 1 60); do
  curl -sf -o /dev/null "http://localhost:$port/health" && break
  kill -0 "$api_pid" 2>/dev/null || { echo "QuotesApi exited during start-up:" >&2; tail -20 "$work/api.log" >&2; exit 1; }
  sleep 0.5
done

QUOTES_API_URL="http://localhost:$port" \
QUOTES_WRITER_EMAIL=contract-writer@example.test \
QUOTES_WRITER_PASSWORD="$writer_password" \
CONTRACT_TRANSCRIPT="$transcript" \
  node --test --test-reporter=spec "$here/quotes-api.contract.test.mjs"
