#!/usr/bin/env python3
"""Summarizes k6 --summary-export files named run<n>-<ef|dapper>.json (read-only).
usage: python3 summarize-results.py [results-dir]      (default: ./results next to this script)

Throughput note. k6's summary `rate` for http_reqs is count divided by the WHOLE test duration, not by the measured scenario's window.
In authors-with-quotes.js the measured scenario starts at 10 s and lasts 60 s, so the test lasts about 70 s and
  rate = count / ~70 s.            The measured-window throughput is therefore reported here as  count / 60 s  (approximate: a few requests that were
already in flight when the 60 s ended are completed and counted, at most one per VU).
"""
import glob, json, os, re, statistics as st, sys

MEASURE_SECONDS = 60.0
d = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "results")
files = sorted(glob.glob(os.path.join(d, "run*-*.json")), key=lambda f: int(re.search(r"run(\d+)-", f).group(1)))
rows = []
for f in files:
    n, impl = re.search(r"run(\d+)-(\w+)\.json", f).groups()
    m = json.load(open(f))["metrics"]
    rq, dur = m["http_reqs{scenario:measure}"], m["http_req_duration{scenario:measure}"]
    allq = m["http_reqs"]
    rows.append(dict(n=int(n), impl=impl, count=rq["count"], k6_rate=rq["rate"], denom=rq["count"] / rq["rate"],
                     all_count=allq["count"], window=rq["count"] / MEASURE_SECONDS,
                     p50=dur["med"], p95=dur["p(95)"], p99=dur["p(99)"], mx=dur["max"],
                     failed=m["http_req_failed{scenario:measure}"].get("value", 0), checks=m["checks{scenario:measure}"].get("value", 0)))
print("run impl   | measured reqs | k6 rate (whole run) | implied denominator | reqs/60 s window | p50   p95   p99    max   | failed checks")
for r in rows:
    print(f"{r['n']:>3} {r['impl']:<6} | {r['count']:>13,} | {r['k6_rate']:>19.2f} | {r['denom']:>17.2f} s | {r['window']:>16.1f} | {r['p50']:5.1f} {r['p95']:5.1f} {r['p99']:5.1f} {r['mx']:6.1f} | {r['failed']:.0%}  {r['checks']:.0%}")
print()
med = {}
for impl in sorted({r["impl"] for r in rows}):
    rs = [r for r in rows if r["impl"] == impl]
    med[impl] = {k: st.median(r[k] for r in rs) for k in ("count", "k6_rate", "window", "p50", "p95", "p99")}
    print(f"{impl:<7} median of {len(rs)} runs: p50 {med[impl]['p50']:.1f}  p95 {med[impl]['p95']:.1f}  p99 {med[impl]['p99']:.1f} ms | requests {med[impl]['count']:,.0f} | k6 rate {med[impl]['k6_rate']:.1f}/s (whole run) | {med[impl]['window']:.1f}/s (60 s window)")
if "ef" in med and "dapper" in med:
    e, p = med["ef"], med["dapper"]
    print(f"dapper vs ef: p50 {p['p50']/e['p50']-1:+.1%}, p95 {p['p95']/e['p95']-1:+.1%}, p99 {p['p99']/e['p99']-1:+.1%}, throughput {p['count']/e['count']-1:+.1%} (same ratio for either denominator)")
    for k in ("p50", "p95", "p99"):
        ev = [r[k] for r in rows if r["impl"] == "ef"]; dv = [r[k] for r in rows if r["impl"] == "dapper"]
        print(f"  {k} range  ef {min(ev):.1f}-{max(ev):.1f}   dapper {min(dv):.1f}-{max(dv):.1f}   {'ranges overlap' if max(dv) >= min(ev) and max(ev) >= min(dv) else 'ranges do not overlap'}")
