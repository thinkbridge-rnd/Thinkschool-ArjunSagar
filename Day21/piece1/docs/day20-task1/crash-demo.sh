#!/usr/bin/env bash
# Kills the real API process with SIGKILL at two points of the outbox relay, restarts it on the same database, and lets the
# Day 19 consumer process what Azure Service Bus received.
# Usage: docs/day20-task1/crash-demo.sh   (from Day20/piece1; needs dotnet, az login, curl, jq, sqlite3)
set -euo pipefail
here="$(cd "$(dirname "$0")" && pwd)"; root="$(cd "$here/../.." && pwd)"
group=rg-day19-servicebus; namespace=sb-day19-quotes-b8fc7b; topic=quote-events-day20; subscription=author-stats
port=5220; base=http://127.0.0.1:$port
evidence="$here/evidence"; mkdir -p "$evidence"
if (exec 3<>"/dev/tcp/127.0.0.1/$port") 2>/dev/null; then echo "Port $port is already in use." >&2; exit 1; fi

work="$(mktemp -d)"; api=""; worker=""
cleanup() { # only the processes and the directory created here
  for p in $api $worker; do kill "$p" 2>/dev/null || true; wait "$p" 2>/dev/null || true; done
  rm -rf "$work"
}
trap cleanup EXIT

say()  { echo; echo "== $*"; }
fail() { echo "FAILED: $*" >&2; exit 1; }
rows() { sqlite3 -header -column "$work/api.db" "SELECT q.Id AS QuoteId, q.Author, o.EventId, o.CreatedAtUtc, COALESCE(o.SentAtUtc, 'NULL (pending)') AS SentAtUtc
           FROM OutboxMessages o LEFT JOIN Quotes q ON q.Id = json_extract(o.Payload, '\$.QuoteId') ORDER BY o.CreatedAtUtc"; }
pending() { sqlite3 "$work/api.db" "SELECT COUNT(*) FROM OutboxMessages WHERE SentAtUtc IS NULL"; }
counts() { az servicebus topic subscription show -g $group --namespace-name $namespace --topic-name $topic -n $subscription \
             --query "[countDetails.activeMessageCount, countDetails.deadLetterMessageCount]" -o tsv | tr '\t\n' '  '; }
wait_for() { # file pattern seconds [minimum matches]
  for _ in $(seq $(($3 * 5))); do [ "$(grep -c "$2" "$1" || true)" -ge "${4:-1}" ] && return 0; sleep 0.2; done
  tail -5 "$1" >&2; fail "'$2' did not appear in $1"
}
broker_has() { # expected active messages; the counters are updated with a short delay
  local seen=""
  for _ in $(seq 15); do seen="$(counts)"; [ "${seen%% *}" = "$1" ] && break; sleep 1; done
  echo "Service Bus $topic/$subscription: active / dead-lettered = $seen"
  [ "${seen%% *}" = "$1" ] || fail "expected $1 active messages"
}

password="$(openssl rand -hex 16)"; key="$(openssl rand -base64 32)"
start_api() { # pause point, log file
  # env -i: the API sees only these settings, whatever this shell or its configuration has exported.
  (cd "$work/app" && exec env -i PATH="$PATH" HOME="$HOME" ${DOTNET_ROOT:+DOTNET_ROOT="$DOTNET_ROOT"} \
    ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS="$base" \
    Database__Provider=Sqlite ConnectionStrings__DefaultConnection="Data Source=$work/api.db" \
    Azure__Enabled=false Azure__Credential=AzureCli OpenTelemetry__ExportEnabled=false Gateway__Required=false \
    Serilog__MinimumLevel__Override__Microsoft.EntityFrameworkCore.Database.Command=Warning \
    Jwt__SigningKey="$key" Seed__Email=demo@example.com Seed__Password="$password" Seed__CanEditQuotes=true \
    Outbox__Enabled=true Outbox__Namespace=$namespace.servicebus.windows.net Outbox__Topic=$topic Outbox__PollSeconds=1 \
    Outbox__DemoPauseAt="$1" dotnet QuotesApi.dll) > "$2" 2>&1 &
  api=$!
  for _ in $(seq 100); do
    kill -0 $api 2>/dev/null || { tail -5 "$2" >&2; fail "the API did not start"; }
    curl -fs $base/health >/dev/null 2>&1 && break; sleep 0.2
  done
  echo "API started: pid $api, DemoPauseAt=$1"
}
stop_api() { kill $api; local code=0; wait $api || code=$?; echo "API pid $api stopped normally, exit code $code"; api=""; }
crash_api() { # log file
  jq -R -r 'fromjson? | select(.MessageTemplate | startswith("DEMO PAUSE")) | "relay: " + .RenderedMessage' "$1"
  [ "$(jq -R -r 'fromjson? | select(.MessageTemplate | startswith("DEMO PAUSE")) | .Properties.Pid' "$1")" = "$api" ] || fail "the paused process is not pid $api"
  ps -o command= -p $api | grep -q 'QuotesApi.dll' || fail "pid $api is not the API"
  kill -9 $api; local code=0; wait $api 2>/dev/null || code=$?
  echo "kill -9 $api -> exit code $code"; [ $code = 137 ] || fail "expected 137 (128 + SIGKILL)"
  ! grep -q "Application is shutting down\|Outbox relay stopped" "$1" || fail "shutdown code ran"
  echo "no shutdown log line: the process had no chance to clean up"; api=""
}
post() { # author
  local token; token="$(curl -fs $base/api/auth/login -H 'Content-Type: application/json' -d "{\"email\":\"demo@example.com\",\"password\":\"$password\"}" | jq -r .access_token)"
  curl -s $base/api/quotes -H "Authorization: Bearer $token" -H 'Content-Type: application/json' -d "{\"author\":\"$1\",\"text\":\"Outbox crash demo\"}" -w '  HTTP %{http_code}\n'
}
consume() { # log file, deliveries to wait for
  (cd "$work/consumer" && exec env ServiceBus__Namespace=$namespace.servicebus.windows.net \
    dotnet QuotesMessaging.dll worker --subscription $subscription --name stats-A --work-ms 0 --db "$work/consumer.db") > "$1" 2>&1 &
  worker=$!
  wait_for "$1" "COMPLETED" 45 "$2"; sleep 2   # a further, unexpected delivery would show up here
  kill $worker; wait $worker || true; worker=""
  grep -E "RECEIVED|APPLIED|DUPLICATE|COMPLETED" "$1"
}

scenario() { # name, pause point, author, broker messages after the crash, and after recovery
  local crash="$evidence/$1-1-crash.txt" recovery="$evidence/$1-2-recovery.txt" consumer="$evidence/$1-3-consumer.txt"
  say "$1. Crash at $2"
  start_api "$2" "$crash"
  echo "POST /api/quotes"; post "$3"
  wait_for "$crash" "DEMO PAUSE" 40
  crash_api "$crash"
  rows; [ "$(pending)" = 1 ] || fail "the event should still be pending"
  broker_has "$4"

  say "$1. Restart on the same database"
  start_api None "$recovery"
  wait_for "$recovery" "marked sent" 40
  jq -R -r 'fromjson? | select(.MessageTemplate | startswith("Outbox event")) | .Timestamp[11:23] + " " + .RenderedMessage' "$recovery"
  rows; [ "$(pending)" = 0 ] || fail "nothing should be pending"
  broker_has "$5"
  stop_api

  say "$1. Consumer"
  consume "$consumer" "$5"
  [ "$(grep -c RECEIVED "$consumer")" = "$5" ] && [ "$(grep -c APPLIED "$consumer")" = 1 ] || fail "unexpected deliveries"
}

echo "Transactional outbox crash demo, $(date -u +%Y-%m-%dT%H:%M:%SZ)"
dotnet publish "$root/QuotesApi/QuotesApi.csproj" -c Release -o "$work/app" --nologo -v quiet >/dev/null &
build=$!
dotnet publish "$root/QuotesMessaging/QuotesMessaging.csproj" -c Release -o "$work/consumer" --nologo -v quiet >/dev/null
wait $build
broker_has 0

scenario A BeforePublish "Crash Before Publish" 0 1
scenario B AfterPublish  "Crash After Publish"  1 2

say "Final state"
echo "Outbox:"; rows
echo "Consumer deduplication records:"; sqlite3 -header -column "$work/consumer.db" "SELECT Subscription, MessageId, ProcessedAtUtc FROM ProcessedMessages ORDER BY ProcessedAtUtc"
echo "Business effect:"; sqlite3 -header -column "$work/consumer.db" "SELECT Author, QuoteCount FROM AuthorStats ORDER BY Author"
[ "$(sqlite3 "$work/consumer.db" "SELECT COUNT(*) || '/' || SUM(QuoteCount) FROM AuthorStats")" = 2/2 ] || fail "each quote should be counted once"
broker_has 0
echo; echo "PASSED"
