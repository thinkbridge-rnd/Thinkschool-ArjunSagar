#!/usr/bin/env bash
# Local demonstration of the background import. Everything is temporary: SQLite file, signing key and password.
# Usage: docs/day18-task1/demo.sh   (from Day18/piece1; needs dotnet, curl, sqlite3, htpasswd, python3)
set -euo pipefail
cd "$(dirname "$0")/../../QuotesApi"
port=5218; base=http://127.0.0.1:$port
if (exec 3<>"/dev/tcp/127.0.0.1/$port") 2>/dev/null; then echo "Port $port is already in use." >&2; exit 1; fi

work="$(mktemp -d)"; pid=""
cleanup() { # only the process started below, and only after it has ended is its directory removed
  if [ -n "$pid" ]; then kill "$pid" 2>/dev/null || true; wait "$pid" 2>/dev/null || true; fi
  rm -rf "$work"
}
trap cleanup EXIT
curl() { command curl --noproxy '*' "$@"; }
dotnet publish QuotesApi.csproj -c Release -o "$work/app" --nologo -v quiet >/dev/null

password="$(openssl rand -hex 16)"

# env -i: the API sees only these settings, whatever this shell has exported. SimulatedWorkMs is off by default; only here.
settings=(
  PATH="$PATH" HOME="$HOME" ${DOTNET_ROOT:+DOTNET_ROOT="$DOTNET_ROOT"}
  ASPNETCORE_ENVIRONMENT=LocalDemo ASPNETCORE_URLS="$base"
  Database__Provider=Sqlite ConnectionStrings__DefaultConnection="Data Source=$work/demo.db"
  Azure__Enabled=false OpenTelemetry__ExportEnabled=false Gateway__Required=false
  Jwt__SigningKey="$(openssl rand -base64 32)"
  Demo__Email=demo@example.com Demo__PasswordHash="$(htpasswd -bnBC 11 '' "$password" | tr -d ':\n')"
  QuoteImport__SimulatedWorkMs=3000
)
(cd "$work/app" && exec env -i "${settings[@]}" dotnet QuotesApi.dll) > "$work/api.log" 2>&1 &
pid=$!

healthy=no
for _ in $(seq 60); do
  kill -0 "$pid" 2>/dev/null || break
  if curl -fs $base/health >/dev/null 2>&1; then healthy=yes; break; fi
  sleep 0.5
done
if [ $healthy = no ] || ! kill -0 "$pid" 2>/dev/null; then
  echo "The API did not start:" >&2; tail -5 "$work/api.log" >&2; exit 1
fi

json() { python3 -c "import json,sys; print(json.load(sys.stdin)$1)"; }
total() { curl -fs "$base/api/quotes?page=1&size=100" | python3 -c 'import json,sys; print(len(json.load(sys.stdin)))'; }
now() { python3 -c 'import datetime; print(datetime.datetime.now().strftime("%H:%M:%S.%f")[:-3])'; }
token="$(curl -fs $base/api/auth/login -H 'Content-Type: application/json' -d "{\"email\":\"demo@example.com\",\"password\":\"$password\"}" | json '["access_token"]')"
import() {
  echo "$(now)  POST /api/quotes/import"
  curl -s $base/api/quotes/import -H "Authorization: Bearer $token" -H 'Content-Type: application/json' -d "$1" \
    -w '\n              HTTP %{http_code} in %{time_total} s\n' | sed '1s/^/              /'
}

echo "== 1. The response does not wait for the 3 s job"
echo "$(now)  quotes in the API: $(total)"
import '{"quotes":[{"author":"Ada Lovelace","text":"Demo import one"},{"author":"Grace Hopper","text":"Demo import two"}]}'
echo "$(now)  quotes in the API: $(total)   (job still running)"

echo; echo "== 2. The imported quotes appear"
for _ in $(seq 40); do grep -q 'quotes saved' "$work/api.log" && break; sleep 0.25; done
echo "$(now)  quotes in the API: $(total)"
curl -fs "$base/api/quotes?page=1&size=100" | json '[-2:]'

echo; echo "== 3. SIGTERM with one job running and one waiting"
import '{"quotes":[{"author":"X","text":"Running at shutdown"}]}'
import '{"quotes":[{"author":"X","text":"Waiting at shutdown"}]}'
sleep 0.5
echo "$(now)  kill -TERM"
kill -TERM "$pid"; code=0; wait "$pid" || code=$?; pid=""
echo "$(now)  process ended with exit code $code"
echo "              rows in the database file: $(sqlite3 "$work/demo.db" 'select count(*) from Quotes'), from the interrupted jobs: $(sqlite3 "$work/demo.db" "select count(*) from Quotes where Author='X'")"

echo; echo "== API log (UTC offset as logged)"
python3 - "$work/api.log" <<'P'
import json, sys
for line in open(sys.argv[1]):
    try: e = json.loads(line)
    except ValueError: continue
    m = e.get("RenderedMessage", "")
    if any(k in m for k in ("Import job", "import worker", "shutting down", "/import")) or e["Level"] in ("Error", "Fatal"):
        print(e["Timestamp"][11:23], e["Level"][:4], m)
P
