// Day 11 Task 1: bounded load against the deliberately slow endpoint.
// 1 VU sends 10 warm-up requests (not reported), then 5 VUs send requests back to back for DURATION (default 30s).
// Usage: k6 run --summary-export=run1.json authors-with-quotes.js        (BASE_URL, DURATION can be overridden with -e)
import http from 'k6/http';
import { check } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5198';
const DURATION = __ENV.DURATION || '30s';

export const options = {
  scenarios: {
    warmup: { executor: 'per-vu-iterations', vus: 1, iterations: 10, maxDuration: '30s' },
    measure: { executor: 'constant-vus', vus: 5, duration: DURATION, startTime: '15s' },
  },
  // Always-true thresholds: they only make k6 report the measured scenario as its own sub-metrics.
  thresholds: {
    'http_req_duration{scenario:measure}': ['max>=0'],
    'http_req_failed{scenario:measure}': ['rate>=0'],
    'http_reqs{scenario:measure}': ['count>=0'],
    'checks{scenario:measure}': ['rate>=0'],
  },
  summaryTrendStats: ['min', 'med', 'p(90)', 'p(95)', 'p(99)', 'max', 'avg'],
};

export default function () {
  const res = http.get(`${BASE_URL}/api/perf/authors-with-quotes?take=50`);
  check(res, {
    'status is 200': (r) => r.status === 200,
    '50 authors, each with quotes': (r) => {
      const body = r.json();
      return body.length === 50 && body.every((a) => a.quotes.length > 0 && a.quotes.length === a.quoteCount);
    },
  });
}
