#!/usr/bin/env bash
# Browser verification of routing against the PRODUCTION build and the REAL QuotesApi, on a new SQLite database in a private
# temp folder with throwaway credentials. Everything it starts is stopped and removed on exit; other processes are untouched.
# Usage: npx ng build && scripts/routing/run-routing-check.sh [output-dir]    (API_PORT 5293, WEB_PORT 4300 by default)
#        KEEP=1 scripts/routing/run-routing-check.sh   → no checks: seeds, prints a login and serves until Ctrl+C (manual use)
#        CHECK=state scripts/routing/run-routing-check.sh [output-dir]   → scripts/state/state-check.mjs, starting from an EMPTY library
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; api_dir="$(cd "$here/../../../QuotesApi" && pwd)"
api_port="${API_PORT:-5293}"; web_port="${WEB_PORT:-4300}"
for p in "$api_port" "$web_port"; do
  if lsof -nP -iTCP:"$p" -sTCP:LISTEN >/dev/null 2>&1; then echo "Port $p is in use; set API_PORT / WEB_PORT." >&2; exit 1; fi
done
work="$(mktemp -d)"; chmod 700 "$work"; api_pid=""; web_pid=""
cleanup() { for p in $web_pid $api_pid; do kill "$p" 2>/dev/null || true; wait "$p" 2>/dev/null || true; done; rm -rf "$work"; }
trap cleanup EXIT
trap 'exit 130' INT TERM
dotnet build "$api_dir/QuotesApi.csproj" -nologo -v q >/dev/null
export QUOTES_EMAIL=routing-check@example.test QUOTES_PASSWORD="$(openssl rand -hex 12)Aa1!"
( cd "$api_dir"; ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="http://localhost:$api_port" \
  ConnectionStrings__DefaultConnection="Data Source=$work/routing.db" Database__Provider=Sqlite Azure__Enabled=false \
  Perf__Profiling=false Jwt__SigningKey="$(openssl rand -base64 32)" OpenTelemetry__ExportEnabled=false \
  Seed__Email="$QUOTES_EMAIL" Seed__Password="$QUOTES_PASSWORD" Seed__CanEditQuotes=true \
  exec dotnet bin/Debug/net10.0/QuotesApi.dll >"$work/api.log" 2>&1 ) & api_pid=$!
API_URL="http://localhost:$api_port" node "$here/serve-dist.mjs" "$web_port" >"$work/web.log" 2>&1 & web_pid=$!
for _ in $(seq 60); do curl -sf -o /dev/null "http://localhost:$api_port/health" && break
  kill -0 "$api_pid" 2>/dev/null || { tail -20 "$work/api.log" >&2; exit 1; }; sleep 0.5; done
export BASE_URL="http://localhost:$web_port"
[[ "${CHECK:-routing}" == state ]] || node "$here/seed.mjs"
if [[ "${KEEP:-}" == 1 ]]; then
  echo "Open $BASE_URL/quotes   email: $QUOTES_EMAIL   password: $QUOTES_PASSWORD   (temporary; Ctrl+C removes everything)"
  wait "$web_pid"
else
  node "$here/../${CHECK:-routing}/${CHECK:-routing}-check.mjs" "${1:-$work/out}"
fi
