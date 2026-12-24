#!/bin/zsh
# Six interleaved 60 s k6 runs against the profiling app: EF, Dapper, Dapper, EF, EF, Dapper (the order and parameters of the measured series).
# usage: ./bench-interleaved.sh        (run from any directory)
# Requires: k6, docker, curl, lsof, top and vm_stat on PATH; the Release build; a RUNNING SQL Server container; port 5198 free.
# Environment (all optional):
#   QUOTES_SQL_CONTAINER  SQL Server container name (default: quotes-n1-sql); also used by start-profiling-app.sh
#   BENCH_OUT             output directory (default: a new timestamped folder under $TMPDIR, so committed evidence in load/results is never overwritten)
# Writes run<n>-<ef|dapper>.json/.txt (k6 exports), run-conditions (meta.txt) and api.log into BENCH_OUT.
# Credentials are not needed here: the launcher reads the SQL password from the container's environment.
LOAD_DIR="${0:A:h}"
C="${QUOTES_SQL_CONTAINER:-quotes-n1-sql}"
R="${BENCH_OUT:-${TMPDIR:-/tmp}/quotes-bench-$(date +%Y%m%d-%H%M%S)}"; mkdir -p "$R"
cd "$LOAD_DIR" || exit 1
PID=""; K=""
# On any exit (normal end, failed gate, Ctrl-C, kill) stop ONLY the processes this script launched: the application and the current k6 run, by PID.
cleanup() {
  trap - EXIT INT TERM HUP
  [[ -n "$K" ]] && kill -0 "$K" 2>/dev/null && kill "$K" 2>/dev/null
  [[ -n "$PID" ]] && kill -0 "$PID" 2>/dev/null && { kill "$PID" 2>/dev/null; wait "$PID" 2>/dev/null; }
}
trap cleanup EXIT
trap 'echo "interrupted"; exit 130' INT TERM HUP
lsof -nP -iTCP:5198 -sTCP:LISTEN >/dev/null && { echo "5198 busy, aborting"; exit 1; }
"$LOAD_DIR/start-profiling-app.sh" QuotesPerformanceTask2 Warning "$R/api.log" & PID=$!
for i in $(seq 1 60); do curl -sf http://127.0.0.1:5198/health >/dev/null && break; sleep 0.5; done
L=$(lsof -nP -iTCP:5198 -sTCP:LISTEN -t | head -1)
[ "$L" = "$PID" ] || { echo "listener $L is not my process $PID, aborting"; exit 1; }
echo "listener pid $L is my launched process" | tee "$R/meta.txt"
n=0
for impl in ef dapper dapper ef ef dapper; do
  n=$((n+1))
  # idle gate: wait up to 60 s for >= 85% host CPU idle (top, 2nd sample); if it is not met the benchmark ABORTS (no run is started under load)
  gate=0
  for t in 1 2 3 4 5 6 7 8 9 10 11 12; do
    idle=$(top -l 2 -n 0 -s 2 | grep "CPU usage" | tail -1 | sed -E 's/.* ([0-9.]+)% idle.*/\1/')
    if [[ -n "$idle" && "${idle%.*}" -ge 85 ]]; then gate=1; break; fi
    sleep 5
  done
  if [[ $gate -ne 1 ]]; then echo "idle gate not met within 60 s before run $n (idle=${idle:-unknown}%); aborting" | tee -a "$R/meta.txt"; exit 1; fi
  po0=$(vm_stat | awk '/Pageouts/{print $2}' | tr -d .); so0=$(vm_stat | awk '/Swapouts/{print $2}' | tr -d .)
  echo "run $n impl=$impl idle=${idle}% load=$(sysctl -n vm.loadavg)" | tee -a "$R/meta.txt"
  k6 run --quiet --summary-export="$R/run$n-$impl.json" authors-with-quotes.js -e ENDPOINT=$impl > "$R/run$n-$impl.txt" 2>&1 &
  K=$!
  sleep 40; ps -o pid,%cpu,rss,command -p $PID,$K 2>/dev/null | awk 'NR>1{print "  mid-run cpu% "$2" rss_kb "$3" "$4}' | sed 's#/.*/##' | tee -a "$R/meta.txt"
  docker stats --no-stream --format '  mid-run sql container cpu {{.CPUPerc}} mem {{.MemUsage}}' "$C" | tee -a "$R/meta.txt"
  wait $K; echo "  k6 exit=$?" | tee -a "$R/meta.txt"; K=""
  po1=$(vm_stat | awk '/Pageouts/{print $2}' | tr -d .); so1=$(vm_stat | awk '/Swapouts/{print $2}' | tr -d .)
  echo "  pageouts +$((po1-po0)) swapouts +$((so1-so0))" | tee -a "$R/meta.txt"
  sleep 30
done
cleanup
echo "commands logged (should be 0): $(grep -c 'Executed DbCommand' "$R/api.log")" | tee -a "$R/meta.txt"
echo done | tee -a "$R/meta.txt"
