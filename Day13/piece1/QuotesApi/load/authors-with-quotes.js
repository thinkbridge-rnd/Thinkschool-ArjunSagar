// Day 12 Task 2: bounded load against ONE of the two perf endpoints, so EF and Dapper get an identical workload and identical checks.
// 1 VU sends 10 warm-up requests (not reported), then 5 VUs send requests back to back for DURATION (default 60s).
// Usage: k6 run --summary-export=run1.json authors-with-quotes.js -e ENDPOINT=ef|dapper     (BASE_URL, DURATION, TAKE can be overridden with -e)
import http from 'k6/http';
import { check, fail } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://127.0.0.1:5198';
const DURATION = __ENV.DURATION || '60s';
const TAKE = __ENV.TAKE || '50';
const EXPECTED_AUTHORS = parseInt(TAKE, 10);   // the endpoint returns exactly `take` authors (the dataset has 350)
if (!(EXPECTED_AUTHORS >= 1 && EXPECTED_AUTHORS <= 100) || String(EXPECTED_AUTHORS) !== TAKE) fail('TAKE must be an integer from 1 to 100');
const PATHS = { ef: '/api/perf/authors-with-quotes', dapper: '/api/perf/authors-with-quotes/dapper' };
const PATH = PATHS[__ENV.ENDPOINT];
if (!PATH) fail('Set -e ENDPOINT=ef or -e ENDPOINT=dapper');

export const options = {
  scenarios: {
    warmup: { executor: 'per-vu-iterations', vus: 1, iterations: 10, maxDuration: '30s' },
    measure: { executor: 'constant-vus', vus: 5, duration: DURATION, startTime: '10s' },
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
  const res = http.get(`${BASE_URL}${PATH}?take=${TAKE}`);
  check(res, {
    'status is 200': (r) => r.status === 200,
    [`${EXPECTED_AUTHORS} authors, each with quotes`]: (r) => {   // for the measured TAKE=50 this is the same check name as before
      const body = r.json();
      return body.length === EXPECTED_AUTHORS && body.every((a) => a.quotes.length > 0 && a.quotes.length === a.quoteCount);
    },
  });
}
