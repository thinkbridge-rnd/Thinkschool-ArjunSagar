// A minimal Chrome DevTools driver and check runner, shared by routing/routing-check.mjs and state/state-check.mjs.
// Moved out of Day 16 Task 1's routing-check.mjs; the only addition is that axe() also reports the measured colours.
import { spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const BASE = process.env.BASE_URL;
const OUT = process.argv[2] ?? 'out';
const DIST = join(dirname(fileURLToPath(import.meta.url)), '../dist/QuotesWeb/browser');
const CHROME = process.env.CHROME_PATH ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
mkdirSync(OUT, { recursive: true });
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const chunkWith = (marker) => {
  const hits = readdirSync(DIST).filter((f) => f.endsWith('.js') && readFileSync(join(DIST, f), 'utf8').includes(marker));
  if (hits.length !== 1) throw new Error(`expected exactly one chunk containing ${marker}, got ${hits}`);
  return hits[0];
};
export const DETAIL = chunkWith('app-quote-detail');
export const SIGNIN = chunkWith('app-sign-in-page');
const AXE = readFileSync(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8');

async function open(name) {
  const profile = mkdtempSync(join(tmpdir(), 'quotes-chrome-'));
  const chrome = spawn(CHROME, ['--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run',
    '--no-default-browser-check', '--window-size=1280,900', 'about:blank'], { stdio: ['ignore', 'ignore', 'pipe'] });
  const port = await new Promise((res, rej) => {
    let text = '';
    chrome.stderr.on('data', (d) => { text += d; const m = /127\.0\.0\.1:(\d+)/.exec(text); if (m) res(m[1]); });
    setTimeout(() => rej(new Error('Chrome did not start')), 20000).unref();
  });
  const target = await (await fetch(`http://127.0.0.1:${port}/json/new?about:blank`, { method: 'PUT' })).json();
  const ws = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((r) => (ws.onopen = r));
  let next = 0;
  const waiting = new Map(), requests = [], console_ = [], results = [], notes = {};
  const p = { requests, console: console_, results, notes, onPaused: null };
  p.send = (method, params = {}) => new Promise((res, rej) => { waiting.set(++next, { res, rej, method }); ws.send(JSON.stringify({ id: next, method, params })); });
  ws.onmessage = (m) => {
    const d = JSON.parse(m.data);
    if (d.id) { const w = waiting.get(d.id); waiting.delete(d.id); return d.error ? w.rej(new Error(`${w.method}: ${d.error.message}`)) : w.res(d.result); }
    const e = d.params;
    if (d.method === 'Network.requestWillBeSent') requests.push({ id: e.requestId, method: e.request.method, path: e.request.url.replace(BASE, ''), auth: 'Authorization' in e.request.headers });
    const r = requests.findLast((x) => x.id === e.requestId);
    if (d.method === 'Network.responseReceived' && r) r.status = e.response.status;
    if (d.method === 'Network.loadingFailed' && r) r.failed = e.canceled ? 'canceled' : e.errorText;
    if (d.method === 'Runtime.exceptionThrown') console_.push(`exception: ${e.exceptionDetails.exception?.description ?? e.exceptionDetails.text}`);
    if (d.method === 'Runtime.consoleAPICalled' && ['error', 'warning'].includes(e.type)) console_.push(`${e.type}: ${e.args.map((a) => a.description ?? a.value).join(' ')}`);
    if (d.method === 'Fetch.requestPaused') p.onPaused(e);
  };
  for (const domain of ['Page', 'Network', 'Runtime']) await p.send(`${domain}.enable`);
  await p.send('Network.setCacheDisabled', { cacheDisabled: true });
  p.eval = async (expression) => {
    const r = await p.send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
    if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description ?? r.exceptionDetails.text);
    return r.result.value;
  };
  p.until = async (expression, what = expression, ms = 8000) => {
    for (const end = Date.now() + ms; Date.now() < end; await sleep(30)) if (await p.eval(`!!(${expression})`)) return;
    throw new Error(`timed out waiting for ${what} at ${await p.url()}`);
  };
  p.untilRequest = async (test, what) => {
    for (const end = Date.now() + 8000; Date.now() < end; await sleep(20)) { const r = requests.find(test); if (r) return r; }
    throw new Error(`timed out waiting for request ${what}`);
  };
  p.url = () => p.eval('location.pathname + location.search');
  p.text = (sel) => p.eval(`document.querySelector(${JSON.stringify(sel)})?.textContent.replace(/\\s+/g, ' ').trim() ?? null`);
  p.check = (what, ok, seen) => results.push({ what, ok: !!ok, ...(seen === undefined ? {} : { seen }) });
  p.load = async (path) => { await p.send('Page.navigate', { url: BASE + path }); await p.until(`document.querySelector('main > router-outlet + *')`, `page ${path}`); };
  /** What typing a URL does without a reload (which would end the in-memory session): a history entry plus popstate. */
  p.go = (path) => p.eval(`history.pushState(null, '', ${JSON.stringify(path)}); dispatchEvent(new PopStateEvent('popstate'))`);
  p.click = (sel) => p.eval(`document.querySelector(${JSON.stringify(sel)}).click()`);
  p.card = (id) => p.click(`a[data-quote-id="${id}"]`);
  p.cards = () => p.until(`document.querySelector('li.card')`, 'the list');
  p.signIn = async (prefix = 'page-signin') => {
    await p.until(`document.getElementById('${prefix}-email')`, 'the sign-in form');
    await p.eval(`for (const [id, v] of [['email', ${JSON.stringify(process.env.QUOTES_EMAIL)}], ['password', ${JSON.stringify(process.env.QUOTES_PASSWORD)}]]) {
      const i = document.getElementById('${prefix}-' + id); i.value = v; i.dispatchEvent(new Event('input')); }
      document.getElementById('${prefix}-email').form.requestSubmit()`);
    await p.until(`document.querySelector('.account')`, 'signed in');
  };
  p.signOut = () => p.eval(`[...document.querySelectorAll('app-auth-control button')].find((b) => b.textContent.trim() === 'Sign out').click()`);
  p.headerSignIn = async () => { await p.eval(`[...document.querySelectorAll('app-auth-control button')].find((b) => b.textContent.trim() === 'Sign in').click()`); await p.signIn('header-signin'); };
  p.intercept = async (patterns, handler) => { p.onPaused = handler; await p.send('Fetch.enable', { patterns: patterns.map((urlPattern) => ({ urlPattern })) }); };
  p.reply = (e, status, body) => p.send('Fetch.fulfillRequest', { requestId: e.requestId, responseCode: status, responseHeaders: [{ name: 'content-type', value: 'application/json' }], body: Buffer.from(JSON.stringify(body)).toString('base64') });
  p.pass = (e) => p.send('Fetch.continueRequest', { requestId: e.requestId });
  p.shot = async (file) => writeFileSync(join(OUT, `${name}-${file}.png`), Buffer.from((await p.send('Page.captureScreenshot')).data, 'base64'));
  p.axe = async (where) => { await p.eval(`window.axe || (() => { ${AXE} })(); 1`); const v = await p.eval(`Promise.all(document.getAnimations().map((a) => a.finished.catch(() => 0))).then(() => axe.run(document)).then((r) => r.violations.map((v) => v.id + ': ' + v.nodes[0].target + ' ' + (v.nodes[0].any[0]?.message ?? '')))`); p.check(`axe: no violations on ${where} (includes colour contrast)`, v.length === 0, v); };
  p.chunk = (file) => requests.filter((r) => r.path === `/${file}`).length;
  p.detailCalls = () => requests.filter((r) => r.path.startsWith('/api/quotes/'));
  p.close = async () => { ws.close(); const gone = new Promise((r) => chrome.once('exit', r)); chrome.kill(); await gone; rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 }); };
  return p;
}
/** Runs every section in its own Chrome and exits with the result. `quiet` sections may log console errors. */
export async function runSections(sections, reportName, quiet = []) {
const only = process.env.ONLY?.split(',');
const report = {};
await Promise.all(Object.entries(sections).filter(([n]) => !only || only.includes(n)).map(async ([name, run]) => {
  let p;
  try {
    p = await open(name); await run(p);
    if (!quiet.includes(name)) p.check('no console error, warning or unhandled exception', p.console.length === 0, p.console);
  } catch (e) { p?.results.push({ what: `section aborted: ${e.message}`, ok: false, seen: p.console }); if (!p) report[name] = { results: [{ what: String(e), ok: false }] }; }
  finally { if (p) { report[name] = { results: p.results, notes: p.notes }; await p.close(); } }
}));
writeFileSync(join(OUT, `${reportName}.json`), JSON.stringify(report, null, 2));
let failed = 0, total = 0;
for (const name of Object.keys(sections)) for (const r of report[name]?.results ?? []) {
  total++; if (!r.ok) failed++;
  console.log(`${r.ok ? 'PASS' : 'FAIL'} [${name}] ${r.what}${!r.ok && r.seen !== undefined ? `\n     saw: ${JSON.stringify(r.seen)}` : ''}`);
}
console.log(`\n${total - failed} of ${total} checks passed`);
process.exit(failed ? 1 : 0);
}
