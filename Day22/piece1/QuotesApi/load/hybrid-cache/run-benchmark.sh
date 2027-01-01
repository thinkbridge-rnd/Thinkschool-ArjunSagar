#!/bin/bash
# Compares GET /api/quotes with the cache off and on: same build, database, data, concurrency and duration.
#
# usage: COUNTERS=/path/to/dotnet-counters ./run-benchmark.sh <output-folder>
# needs: docker, k6, python3, curl, dotnet-counters, and the Release build (dotnet build -c Release)
#
# Starts two containers of its own, with random passwords, and removes only those on exit.
# Database commands are counted by SQL Server itself (sys.dm_exec_query_stats), cache hits by HybridCache's EventSource.
set -euo pipefail

HERE="$(cd "$(dirname "$0")" && pwd)"
APP="$HERE/../.."
OUT="$(mkdir -p "$1" && cd "$1" && pwd)"
COUNTERS="${COUNTERS:-dotnet-counters}"
WORK="$(mktemp -d)"
SQL=quotes-day21-sql
REDIS=quotes-day21-redis
URL=http://127.0.0.1:5221
SECONDS_PER_RUN=20
SA_PASSWORD="Aa1!$(openssl rand -hex 16)"
REDIS_PASSWORD="$(openssl rand -hex 16)"
JWT_KEY="$(openssl rand -base64 32)"
API=""

for name in $SQL $REDIS; do
  if docker inspect "$name" >/dev/null 2>&1; then echo "container $name already exists; not touching it"; exit 1; fi
done
if curl -s -o /dev/null $URL/health; then echo "$URL is already in use"; exit 1; fi

stop_api() { if [ -n "$API" ]; then kill "$API" 2>/dev/null || true; wait "$API" 2>/dev/null || true; API=""; fi; }
cleanup() {
  stop_api
  docker unpause $REDIS >/dev/null 2>&1 || true
  docker rm -f -v $SQL $REDIS >/dev/null 2>&1 || true
  rm -rf "$WORK"
}
trap cleanup EXIT

sql() { docker exec -e SQLCMDPASSWORD="$SA_PASSWORD" $SQL /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -h -1 -W -d "$1" -Q "SET NOCOUNT ON; $2"; }
redis() { docker exec -e REDISCLI_AUTH="$REDIS_PASSWORD" $REDIS redis-cli "$@"; }

# Executions of the paged list query since the last reset.
reset_queries() { sql Quotes "DBCC FREEPROCCACHE WITH NO_INFOMSGS"; }
queries() {
  sql Quotes "SELECT COALESCE(SUM(s.execution_count), 0) FROM sys.dm_exec_query_stats s CROSS APPLY sys.dm_exec_sql_text(s.sql_handle) t
    WHERE t.text LIKE '%FROM [[]Quotes]%OFFSET%' AND t.text NOT LIKE '%dm_exec%'" | tr -d '[:space:]'
}

start_api() { # on|off
  local enabled=false
  if [ "$1" = on ]; then enabled=true; fi
  (cd "$APP" && exec env ASPNETCORE_ENVIRONMENT=Testing Database__Provider=SqlServer Cache__Enabled=$enabled \
    ConnectionStrings__DefaultConnection="Server=tcp:127.0.0.1,14390;Database=Quotes;User Id=sa;Password=$SA_PASSWORD;TrustServerCertificate=True" \
    ConnectionStrings__Redis="127.0.0.1:6390,password=$REDIS_PASSWORD" Jwt__SigningKey="$JWT_KEY" \
    Serilog__MinimumLevel__Default=Warning \
    dotnet bin/Release/net10.0/QuotesApi.dll --urls $URL) >>"$WORK/api.log" 2>&1 &
  API=$!
  for _ in $(seq 1 120); do
    curl -sf -o /dev/null $URL/health && return
    kill -0 "$API" 2>/dev/null || break
    sleep 0.25
  done
  echo "the API did not start"; tail -5 "$WORK/api.log"; exit 1
}

# HybridCache only counts while something is listening, so the totals start at zero here.
start_counters() { # name, seconds
  "$COUNTERS" collect -p "$API" --counters Microsoft-Extensions-HybridCache --refresh-interval 1 --format csv \
    --duration "00:00:$2" -o "$OUT/$1.csv" >/dev/null 2>&1 &
  COUNTING=$!
  sleep 3
}

k6run() { # name, then KEY=value settings
  local name=$1; shift
  local settings=(); for s in "$@"; do settings+=(-e "$s"); done
  k6 run --quiet -e BASE_URL=$URL -e OUT="$WORK/$name.json" "${settings[@]}" "$HERE/quotes-list.js" >/dev/null
}

record() { # name, cache, query count, counters name: one line of results
  python3 - "$WORK/$1.json" "$OUT/${4:-none}.csv" "$OUT/results.jsonl" "$1" "$2" "$3" <<'PY'
import csv, json, os, sys
k6, counters, results, name, cache, queries = sys.argv[1:]
row = {"name": name, "cache": cache, "dbQueries": int(queries), **json.load(open(k6))}
if cache == "on" and os.path.exists(counters):
    last = {r["Counter Name"]: float(r["Mean/Increment"]) for r in csv.DictReader(open(counters))}
    row["counters"] = {k.lower().replace("total ", ""): int(v) for k, v in last.items() if k.startswith("Total")}
open(results, "a").write(json.dumps(row) + "\n")
print(json.dumps(row))
PY
}

: >"$OUT/results.jsonl"
echo "== starting SQL Server and Redis"
docker run -d --name $SQL -p 127.0.0.1:14390:1433 -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD="$SA_PASSWORD" mcr.microsoft.com/mssql/server:2022-latest >/dev/null
docker run -d --name $REDIS -p 127.0.0.1:6390:6379 redis:7-alpine redis-server --save "" --requirepass "$REDIS_PASSWORD" >/dev/null
for i in $(seq 1 60); do sql master "SELECT 1" >/dev/null 2>&1 && break; sleep 1; done
sql master "CREATE DATABASE Quotes"
start_api off # applies the migrations
sql Quotes "INSERT INTO Quotes (Author, Text, IsDeleted) SELECT CONCAT('Author ', value % 350), CONCAT('Quote ', value, ' ', REPLICATE('x', 150)), 0 FROM GENERATE_SERIES(1, 10000)"
stop_api
echo "10000 quotes seeded"

echo "== load: 50 users, ${SECONDS_PER_RUN}s per run, alternating order"
n=0
for cache in off on on off off on; do
  n=$((n + 1)); name="load-$n-$cache"
  redis FLUSHALL >/dev/null
  start_api $cache
  k6run warmup MODE=load PAGE=2 DURATION=4s # another key, before anything is counted
  start_counters "$name" $((SECONDS_PER_RUN + 8))
  reset_queries
  k6run "$name" MODE=load PAGE=1 DURATION=${SECONDS_PER_RUN}s
  count=$(queries)
  wait $COUNTING || true
  record "$name" $cache "$count" "$name"
  stop_api
done

echo "== cold cache: 100 simultaneous requests for one uncached page, 5 rounds"
for cache in off on; do
  redis FLUSHALL >/dev/null
  start_api $cache
  start_counters "cold-$cache" 40
  for round in 1 2 3 4 5; do
    reset_queries
    k6run "cold-$cache-$round" MODE=cold PAGE=$((10 + round))
    record "cold-$cache-$round" $cache "$(queries)"
  done
  if [ $cache = on ]; then
    wait $COUNTING || true
    python3 -c 'import csv,sys; print("counters over the 5 rounds:", {r["Counter Name"]: int(float(r["Mean/Increment"])) for r in csv.DictReader(open(sys.argv[1])) if r["Counter Name"].startswith("Total")})' "$OUT/cold-on.csv"
  else
    kill $COUNTING 2>/dev/null || true; wait $COUNTING 2>/dev/null || true
  fi
  stop_api
done

echo "== Redis keeps the list across a restart of the API"
redis FLUSHALL >/dev/null
start_api on
curl -sf "$URL/api/quotes?page=1&size=10" >"$WORK/before.json"
sleep 0.5 # Redis is written just after the response
stop_api
echo "API stopped. Redis key, seconds left: $(redis --scan --pattern '*list*') $(redis TTL 'quotes-api:quotes:list:v1:1:10')"
start_api on
start_counters restart 6
reset_queries
curl -sf "$URL/api/quotes?page=1&size=10" >"$WORK/after.json"
echo "first request of the new process: list queries in SQL Server = $(queries), same body = $(cmp -s "$WORK/before.json" "$WORK/after.json" && echo yes || echo no)"
wait $COUNTING || true
python3 -c 'import csv,sys; print("counters:", {r["Counter Name"]: int(float(r["Mean/Increment"])) for r in csv.DictReader(open(sys.argv[1])) if r["Counter Name"].startswith("Total")})' "$OUT/restart.csv"

echo "== Redis stops answering (container paused)"
docker pause $REDIS >/dev/null
for page in 21 22; do curl -s -o /dev/null -w "uncached page $page: HTTP %{http_code} in %{time_total}s\n" "$URL/api/quotes?page=$page&size=10"; done
curl -s -o /dev/null -w "same page again, from memory: HTTP %{http_code} in %{time_total}s\n" "$URL/api/quotes?page=22&size=10"
docker unpause $REDIS >/dev/null
echo "== done"
