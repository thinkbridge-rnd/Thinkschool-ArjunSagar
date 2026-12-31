// GET /api/quotes, started by run-benchmark.sh.
//   MODE=load  50 users send requests back to back for DURATION
//   MODE=cold  100 users open their connections first, then all ask for the same uncached page at the same moment
import http from 'k6/http';
import { check, sleep } from 'k6';

const { BASE_URL, OUT, MODE, PAGE = '1', DURATION = '20s' } = __ENV;

export const options = {
  scenarios: {
    main: MODE === 'cold'
      ? { executor: 'per-vu-iterations', vus: 100, iterations: 1, maxDuration: '30s' }
      : { executor: 'constant-vus', vus: 50, duration: DURATION },
  },
  thresholds: { 'http_req_duration{name:list}': ['max>=0'], 'http_reqs{name:list}': ['count>=0'] }, // only to report them
  summaryTrendStats: ['med', 'p(95)', 'p(99)', 'max'],
};

export function setup() {
  return { startAt: Date.now() + 1500 };
}

export default function ({ startAt }) {
  if (MODE === 'cold') {
    http.get(`${BASE_URL}/health`, { tags: { name: 'health' } });
    sleep(Math.max(0, startAt - Date.now()) / 1000);
  }
  const res = http.get(`${BASE_URL}/api/quotes?page=${PAGE}&size=10`, { tags: { name: 'list' } });
  check(res, { '200 with 10 quotes': (r) => r.status === 200 && r.json().length === 10 });
}

export function handleSummary({ metrics }) {
  const time = metrics['http_req_duration{name:list}'].values;
  return {
    [OUT]: JSON.stringify({
      requests: metrics['http_reqs{name:list}'].values.count,
      failedChecks: metrics.checks.values.fails,
      p50: time.med, p95: time['p(95)'], p99: time['p(99)'], max: time.max,
    }),
  };
}
