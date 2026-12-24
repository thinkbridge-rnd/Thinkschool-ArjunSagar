#!/usr/bin/env node
/**
 * Rendered-layout regression check (Day 14 Task 1 review finding: horizontal overflow and list/panel overlap).
 *
 * Unit tests run in jsdom, which has no layout engine, so they cannot prove anything about widths, wrapping or overlap.
 * This script drives a real headless Chrome through the DevTools protocol (Node's built-in WebSocket; no npm
 * dependencies), measures the rendered page and fails (exit 1) on any violation. It also sends real key events to
 * check focus movement for the dialogs and the detail panel.
 *
 * Opening a quote needs a session (Day 16): each width is first redirected to /sign-in, measured there, and signs in.
 * Without --fixtures, set QUOTES_EMAIL and QUOTES_PASSWORD to an account of the running API.
 *
 * Usage (with `ng serve` running; in default mode also the API behind its proxy):
 *   node scripts/layout-check.mjs                 # real data from the running API (expects a quote with a 200-char unbroken author)
 *   node scripts/layout-check.mjs --fixtures      # deterministic: /api is answered by the script with extreme fixtures
 * Env: BASE_URL (default http://localhost:4200), CHROME_PATH, OUT_DIR (screenshots + JSON), WIDTHS (e.g. "360,768,1280").
 */
import { spawn } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

const FIXTURES = process.argv.includes('--fixtures');
const BASE_URL = process.env.BASE_URL ?? 'http://localhost:4200';
const CHROME =
  process.env.CHROME_PATH ?? '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
const OUT_DIR = process.env.OUT_DIR ?? mkdtempSync(join(tmpdir(), 'layout-check-out-'));
const WIDTHS = (process.env.WIDTHS ?? '360,768,1280').split(',').map(Number);
const HEIGHT = 900;
mkdirSync(OUT_DIR, { recursive: true });

// ---------- fixtures (only with --fixtures) ----------
const LONG_AUTHOR = 'a'.repeat(200);
const LONG_TEXT = 'b'.repeat(1000);
const LONG_EMAIL = `${'x'.repeat(240)}@example.test`; // 253 characters, no break opportunity
const fixtureQuotes = [
  { id: 1, author: LONG_AUTHOR, text: LONG_TEXT },
  {
    id: 2,
    author: 'Edsger W. Dijkstra',
    text: 'The question of whether a computer can think is no more interesting than the question of whether a submarine can swim. '
      .repeat(4)
      .trim(),
  },
  ...Array.from({ length: 8 }, (_, i) => ({
    id: i + 3,
    author: `Author ${i + 3}`,
    text: `A short quote number ${i + 3}.`,
  })),
];

// ---------- CDP plumbing ----------
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const profile = mkdtempSync(join(tmpdir(), 'layout-check-profile-'));
const port = 9400 + Math.floor(Math.random() * 400);
const chrome = spawn(
  CHROME,
  [
    '--headless=new',
    `--remote-debugging-port=${port}`,
    `--user-data-dir=${profile}`,
    '--no-first-run',
    '--no-default-browser-check',
    '--hide-scrollbars',
    'about:blank',
  ],
  { stdio: 'ignore' },
);
let browserInfo;
for (let i = 0; i < 60 && !browserInfo; i++) {
  await sleep(250);
  browserInfo = await fetch(`http://127.0.0.1:${port}/json/version`).then(
    (r) => r.json(),
    () => undefined,
  );
}
if (!browserInfo) throw new Error('Chrome did not start (set CHROME_PATH).');
const target = await (
  await fetch(`http://127.0.0.1:${port}/json/new?about:blank`, { method: 'PUT' })
).json();
const sock = new WebSocket(target.webSocketDebuggerUrl);
await new Promise((r) => (sock.onopen = r));
let nextId = 0;
const pending = new Map();
const listeners = new Map();
sock.onmessage = (m) => {
  const d = JSON.parse(m.data);
  if (d.id && pending.has(d.id)) {
    pending.get(d.id)(d);
    pending.delete(d.id);
  } else if (d.method && listeners.has(d.method)) listeners.get(d.method)(d.params);
};
const send = (method, params = {}) =>
  new Promise((res, rej) => {
    const id = ++nextId;
    pending.set(id, (d) =>
      d.error ? rej(new Error(`${method}: ${d.error.message}`)) : res(d.result),
    );
    sock.send(JSON.stringify({ id, method, params }));
  });
const evaluate = async (expression) => {
  const r = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true });
  if (r.exceptionDetails)
    throw new Error(`evaluate failed: ${JSON.stringify(r.exceptionDetails).slice(0, 300)}`);
  return r.result.value;
};
const waitFor = async (expression, ms = 8000) => {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    if (await evaluate(expression)) return;
    await sleep(80);
  }
  throw new Error(`timed out waiting for: ${expression}`);
};
const KEYS = { Enter: 13, Escape: 27, Tab: 9 };
const press = async (key, shift = false) => {
  const base = { key, code: key, windowsVirtualKeyCode: KEYS[key], modifiers: shift ? 8 : 0 };
  await send('Input.dispatchKeyEvent', {
    type: 'keyDown',
    ...base,
    ...(key === 'Enter' ? { text: '\r' } : {}),
  });
  await send('Input.dispatchKeyEvent', { type: 'keyUp', ...base });
  await sleep(150);
};
const EMAIL = FIXTURES ? 'reader@example.test' : process.env.QUOTES_EMAIL;
const PASSWORD = FIXTURES ? 'x' : process.env.QUOTES_PASSWORD;
if (!EMAIL || !PASSWORD) throw new Error('Set QUOTES_EMAIL and QUOTES_PASSWORD, or use --fixtures.');
/** Fills in the sign-in form whose ids start with `prefix` and submits it with Enter from the email field. */
const signIn = async (prefix, email, password) => {
  await evaluate(
    `(() => { const set = (id, v) => { const i = document.getElementById(id); i.value = v; i.dispatchEvent(new Event('input')); }; set('${prefix}-email', ${JSON.stringify(email)}); set('${prefix}-password', ${JSON.stringify(password)}); document.getElementById('${prefix}-email').focus(); })()`,
  );
  await press('Enter');
};
const shot = async (name) => {
  const { data } = await send('Page.captureScreenshot', {
    format: 'png',
    captureBeyondViewport: true,
  });
  writeFileSync(join(OUT_DIR, `${name}.png`), Buffer.from(data, 'base64'));
};

// Real-browser accessibility scan: the locally installed axe-core (devDependency), injected into the page. Unlike the
// jsdom unit tests, this includes colour contrast, because the browser has computed styles and layout.
const AXE_SOURCE = readFileSync(
  createRequire(import.meta.url).resolve('axe-core/axe.min.js'),
  'utf8',
);
const axeScan = async (where) => {
  await evaluate(`window.axe ? true : (() => { ${AXE_SOURCE}; return true; })()`);
  const violations = await evaluate(
    `axe.run(document, { resultTypes: ['violations'] }).then((r) => r.violations.map((v) => v.id + ' (' + v.impact + '): ' + v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join(' | ')))`,
  );
  axeResults[where] = violations;
  check(violations.length === 0, `${where}: axe violations: ${violations.join('; ')}`);
};
const axeResults = {};

if (FIXTURES) {
  const json = (body, status = 200) => ({
    responseCode: status,
    responseHeaders: [{ name: 'content-type', value: 'application/json' }],
    body: Buffer.from(body === null ? '' : JSON.stringify(body)).toString('base64'),
  });
  listeners.set('Fetch.requestPaused', async ({ requestId, request }) => {
    const url = new URL(request.url);
    let reply;
    if (request.method === 'GET' && url.pathname === '/api/quotes') {
      const page = Number(url.searchParams.get('page') ?? 1);
      reply = json(page === 1 ? fixtureQuotes : []);
    } else if (request.method === 'GET' && /^\/api\/quotes\/\d+$/.test(url.pathname)) {
      const q = fixtureQuotes.find((x) => x.id === Number(url.pathname.split('/').pop()));
      reply = q ? json(q) : json({ title: 'Not Found' }, 404);
    } else if (url.pathname === '/api/auth/login') {
      reply = json({
        access_token: 'fixture-token',
        refresh_token: 'fixture-refresh',
        expires_in: 900,
      });
    } else if (url.pathname === '/api/auth/logout') {
      reply = json(null, 204);
    }
    await (reply
      ? send('Fetch.fulfillRequest', { requestId, ...reply })
      : send('Fetch.continueRequest', { requestId }));
  });
  await send('Fetch.enable', { patterns: [{ urlPattern: '*/api/*', requestStage: 'Request' }] });
}

// ---------- in-page geometry probe ----------
const PROBE = `(() => {
  const vw = document.documentElement.clientWidth, vh = innerHeight;
  const rect = (el) => el && el.getBoundingClientRect();
  const hiddenish = (e) => e.closest('.visually-hidden, .account-text, dialog:not([open])') !== null;
  const offenders = [...document.querySelectorAll('body *')].filter((e) => {
    const b = e.getBoundingClientRect();
    return b.width > 0 && b.height > 0 && !hiddenish(e) && (b.right > vw + 0.5 || b.left < -0.5);
  }).slice(0, 5).map((e) => e.tagName.toLowerCase() + '.' + String(e.className).trim().replace(/\\s+/g, '.') + ' [' + Math.round(e.getBoundingClientRect().left) + '..' + Math.round(e.getBoundingClientRect().right) + ']');
  const list = document.querySelector('.list-col'), detail = document.querySelector('.detail-col');
  const lr = rect(list), dr = rect(detail);
  const detailVisible = !!dr && dr.width > 0 && dr.height > 0 && !!document.querySelector('app-quote-detail');
  const overlap = detailVisible ? Math.max(0, Math.min(lr.right, dr.right) - Math.max(lr.left, dr.left)) * Math.max(0, Math.min(lr.bottom, dr.bottom) - Math.max(lr.top, dr.top)) : 0;
  const cards = [...document.querySelectorAll('li.card')].map((c) => {
    const bq = c.querySelector('blockquote'), name = c.querySelector('.author-name') ?? c.querySelector('.author'), b = c.getBoundingClientRect();
    const lh = parseFloat(getComputedStyle(bq).lineHeight);
    return { id: Number(c.querySelector('[data-quote-id]').dataset.quoteId), left: b.left, right: b.right, sw: c.scrollWidth, cw: c.clientWidth,
      lines: Math.round(bq.clientHeight / lh), textChars: bq.textContent.length, authorChars: name.textContent.length,
      footOverflow: c.querySelector('.card-foot').scrollWidth > c.querySelector('.card-foot').clientWidth + 1 };
  });
  const body = document.querySelector('.detail-body'), panel = document.querySelector('.detail');
  const close = document.querySelector('button[aria-label="Close quote details"]');
  const openDialog = document.querySelector('dialog[open]');
  return {
    vw, vh, docScrollWidth: document.documentElement.scrollWidth,
    htmlOverflowX: getComputedStyle(document.documentElement).overflowX, bodyOverflowX: getComputedStyle(document.body).overflowX,
    offenders, list: lr && { left: lr.left, right: lr.right, top: lr.top, bottom: lr.bottom },
    detail: detailVisible ? { left: dr.left, right: dr.right, top: dr.top, bottom: dr.bottom } : null, overlap, cards,
    panel: panel && { height: panel.getBoundingClientRect().height, bodyCH: body.clientHeight, bodySH: body.scrollHeight, bodyCW: body.clientWidth, bodySW: body.scrollWidth,
      quoteChars: body.querySelector('blockquote')?.textContent.length ?? null, authorChars: body.querySelector('.author-name')?.textContent.length ?? null,
      closeInView: !!close && close.getBoundingClientRect().top >= 0 && close.getBoundingClientRect().bottom <= vh },
    dialog: openDialog && { modal: openDialog.matches(':modal'), left: rect(openDialog).left, right: rect(openDialog).right, top: rect(openDialog).top, bottom: rect(openDialog).bottom, sw: openDialog.scrollWidth, cw: openDialog.clientWidth,
      focusInside: openDialog.contains(document.activeElement) },
    headerOverflow: (() => { const h = document.querySelector('.header-inner'); return !!h && h.scrollWidth > h.clientWidth + 1; })(),
    active: document.activeElement ? (document.activeElement.id || document.activeElement.getAttribute('aria-label') || document.activeElement.className || document.activeElement.tagName) : null,
  };
})()`;

const failures = [];
const report = {};
const check = (ok, message) => {
  if (!ok) failures.push(message);
  return ok;
};
const pageChecks = (p, where) => {
  check(
    p.docScrollWidth <= p.vw,
    `${where}: page scrolls horizontally (scrollWidth ${p.docScrollWidth} > ${p.vw})`,
  );
  check(
    !['hidden', 'clip'].includes(p.htmlOverflowX) && !['hidden', 'clip'].includes(p.bodyOverflowX),
    `${where}: page-level overflow-x is ${p.htmlOverflowX}/${p.bodyOverflowX} (would conceal overflow)`,
  );
  check(
    p.offenders.length === 0,
    `${where}: elements outside the viewport: ${p.offenders.join(', ')}`,
  );
  check(!p.headerOverflow, `${where}: header content overflows`);
  for (const c of p.cards) {
    check(
      c.left >= p.list.left - 0.5 && c.right <= p.list.right + 0.5,
      `${where}: card #${c.id} is wider than the list column`,
    );
    check(c.sw <= c.cw + 1 && !c.footOverflow, `${where}: card #${c.id} overflows internally`);
    check(c.lines <= 3, `${where}: card #${c.id} preview shows ${c.lines} lines (max 3)`);
  }
  check(p.overlap === 0, `${where}: list and detail panel overlap (${Math.round(p.overlap)} px²)`);
};

try {
  for (const w of WIDTHS) {
    const r = (report[w] = {});
    try {
      await send('Emulation.setDeviceMetricsOverride', {
        width: w,
        height: HEIGHT,
        deviceScaleFactor: 1,
        mobile: w < 500,
      });
      await send('Page.navigate', { url: BASE_URL });
      await waitFor(`document.querySelectorAll('li.card').length > 0`);
      await sleep(350);

      // 1. List, nothing selected.
      r.list = await evaluate(PROBE);
      pageChecks(r.list, `${w}px list`);
      const extreme = r.list.cards.reduce((a, b) =>
        b.authorChars + b.textChars > a.authorChars + a.textChars ? b : a,
      );
      check(
        extreme.authorChars >= 200 && extreme.textChars >= 1000,
        `${w}px: no extreme quote (200-char author + 1000-char text) on page 1 to test with`,
      );
      check(
        extreme.lines === 3,
        `${w}px: extreme card preview is ${extreme.lines} lines (expected exactly 3)`,
      );
      await shot(`${w}-1-list`);
      await axeScan(`${w}px list`);

      // 2. Extreme quote opened with the keyboard (focus its button, Enter); focus must land on the panel heading.
      await evaluate(`document.querySelector('a[data-quote-id="${extreme.id}"]').focus()`);
      await press('Enter');
      await waitFor(`document.activeElement?.id === 'page-signin-email'`);
      await sleep(300);
      r.signInPage = await evaluate(PROBE);
      check(
        r.signInPage.docScrollWidth <= r.signInPage.vw && r.signInPage.offenders.length === 0,
        `${w}px sign-in page: overflows (${r.signInPage.offenders.join(', ')})`,
      );
      await shot(`${w}-2-signin-page`);
      await axeScan(`${w}px sign-in page`);
      await signIn('page-signin', EMAIL, PASSWORD);
      await waitFor(
        `(document.querySelector('.detail-body blockquote')?.textContent.length ?? 0) >= 1000`,
      );
      await sleep(350);
      r.detailExtreme = await evaluate(PROBE);
      const d = r.detailExtreme;
      pageChecks(d, `${w}px detail(extreme)`);
      check(
        d.active === 'quote-detail-title',
        `${w}px: Enter on View details did not move focus to the panel heading (active: ${d.active})`,
      );
      check(
        d.panel.quoteChars >= 1000 && d.panel.authorChars >= 200,
        `${w}px: detail does not contain the complete quote/author`,
      );
      check(
        d.panel.bodySW <= d.panel.bodyCW + 1,
        `${w}px: detail body scrolls horizontally (${d.panel.bodySW} > ${d.panel.bodyCW})`,
      );
      check(
        d.panel.height <= d.vh,
        `${w}px: detail panel (${Math.round(d.panel.height)}px) is taller than the viewport (${d.vh}px)`,
      );
      check(
        d.panel.bodySH > d.panel.bodyCH,
        `${w}px: the 1000-character quote is not in a bounded vertical scroll region`,
      );
      check(d.panel.closeInView, `${w}px: the Close button is not in view`);
      if (w < 1024)
        check(d.detail.bottom <= d.list.top + 0.5, `${w}px: stacked panel is not above the list`);
      else
        check(d.detail.left >= d.list.right, `${w}px: side panel is not to the right of the list`);
      await shot(`${w}-2-detail-extreme`);
      await axeScan(`${w}px detail(extreme)`);

      // 3. Escape closes the panel and returns focus to the card's button.
      await press('Escape');
      await sleep(200);
      const afterEsc = await evaluate(
        `({ open: !!document.querySelector('app-quote-detail'), active: document.activeElement?.dataset.quoteId })`,
      );
      check(
        !afterEsc.open && afterEsc.active === String(extreme.id),
        `${w}px: Escape did not close the panel and return focus to the card (got ${JSON.stringify(afterEsc)})`,
      );

      // 4. A normal, long natural-language quote.
      const normal =
        r.list.cards.find((c) => c.id !== extreme.id && c.textChars > 80) ??
        r.list.cards.find((c) => c.id !== extreme.id);
      await evaluate(`document.querySelector('a[data-quote-id="${normal.id}"]').click()`);
      await waitFor(`!!document.querySelector('.detail-body blockquote')`);
      await sleep(300);
      r.detailNormal = await evaluate(PROBE);
      pageChecks(r.detailNormal, `${w}px detail(normal)`);
      await shot(`${w}-3-detail-normal`);
      await evaluate(`document.querySelector('button[aria-label="Close quote details"]').click()`);
      await sleep(200);

      // Sections 5 and 6 are about the signed-out dialogs.
      await evaluate(
        `[...document.querySelectorAll('app-auth-control button')].find((b) => b.textContent.trim() === 'Sign out').click()`,
      );
      await sleep(100);

      // 5. Add quote dialog via keyboard: Enter opens it modally with focus inside; Tab never leaves it; Escape closes and restores focus.
      await evaluate(`document.querySelector('.add-button').focus()`);
      await press('Enter');
      await waitFor(`!!document.querySelector('dialog[open]')`);
      await sleep(250);
      r.createDialog = await evaluate(PROBE);
      const c = r.createDialog;
      pageChecks(c, `${w}px add-quote dialog`);
      check(c.dialog.modal, `${w}px: Add quote dialog is not modal`);
      check(
        c.dialog.focusInside,
        `${w}px: focus is not inside the Add quote dialog (active: ${c.active})`,
      );
      check(
        c.dialog.left >= 0 &&
          c.dialog.right <= c.vw &&
          c.dialog.top >= 0 &&
          c.dialog.bottom <= c.vh,
        `${w}px: Add quote dialog is not within the viewport`,
      );
      check(c.dialog.sw <= c.dialog.cw + 1, `${w}px: Add quote dialog scrolls horizontally`);
      let escaped = 0;
      for (let i = 0; i < 14; i++) {
        await press('Tab');
        const inside = await evaluate(
          `(() => { const a = document.activeElement; return !a || a === document.body || !!a.closest('dialog[open]'); })()`,
        );
        if (!inside) escaped++;
      }
      check(
        escaped === 0,
        `${w}px: Tab moved focus to inert page content behind the Add quote dialog`,
      );
      await shot(`${w}-4-add-dialog`);
      await axeScan(`${w}px add-quote dialog`);
      await press('Escape');
      await sleep(200);
      const afterDialog = await evaluate(
        `({ open: !!document.querySelector('dialog[open]'), active: document.activeElement?.className ?? '' })`,
      );
      check(
        !afterDialog.open && afterDialog.active.includes('add-button'),
        `${w}px: Escape did not close the Add quote dialog and return focus to Add quote (${JSON.stringify(afterDialog)})`,
      );

      // 6. Header sign-in dialog (and, with fixtures, a 253-character email in the header afterwards).
      await evaluate(
        `[...document.querySelectorAll('app-auth-control button')].find((b) => b.textContent.trim() === 'Sign in').focus()`,
      );
      await press('Enter');
      await waitFor(`document.activeElement?.id === 'header-signin-email'`);
      r.signInDialog = await evaluate(PROBE);
      pageChecks(r.signInDialog, `${w}px sign-in dialog`);
      check(r.signInDialog.dialog.modal, `${w}px: sign-in dialog is not modal`);
      await shot(`${w}-5-signin-dialog`);
      await axeScan(`${w}px sign-in dialog`);
      if (FIXTURES) {
        await signIn('header-signin', LONG_EMAIL, 'x');
        await waitFor(
          `!document.querySelector('dialog[open]') && !!document.querySelector('.account')`,
        );
        await sleep(250);
        r.signedIn = await evaluate(PROBE);
        pageChecks(r.signedIn, `${w}px signed in (253-char email)`);
        check(
          r.signedIn.active?.includes('account'),
          `${w}px: focus did not move to the account status after signing in (active: ${r.signedIn.active})`,
        );
        await evaluate(`scrollTo(0, 0)`);
        await shot(`${w}-6-signed-in-long-email`);
        await axeScan(`${w}px signed in`);
      } else {
        await press('Escape');
      }
    } catch (e) {
      failures.push(`${w}px: check aborted: ${e.message}`);
    }
  }
} finally {
  writeFileSync(
    join(OUT_DIR, 'layout-check.json'),
    JSON.stringify(
      { mode: FIXTURES ? 'fixtures' : 'live', browser: browserInfo.Browser, report, failures },
      null,
      2,
    ),
  );
  sock.close();
  chrome.kill();
  await sleep(300);
  rmSync(profile, { recursive: true, force: true });
}

console.log(
  `layout-check (${FIXTURES ? 'fixtures' : 'live API'}, ${browserInfo.Browser}, widths ${WIDTHS.join('/')}) → ${OUT_DIR}`,
);
for (const w of WIDTHS) {
  const r = report[w];
  if (!r?.list) continue;
  console.log(
    `  ${w}px: scrollWidth ${r.list.docScrollWidth}/${r.list.vw}; detail(extreme) panel ${Math.round(r.detailExtreme?.panel?.height ?? 0)}px, body ${r.detailExtreme?.panel?.bodyCH}/${r.detailExtreme?.panel?.bodySH}px; overlap ${r.detailExtreme?.overlap}; previews ${r.list.cards.map((c) => c.lines).join('')}`,
  );
}
if (failures.length) {
  console.log(`FAILED (${failures.length}):\n  - ${failures.join('\n  - ')}`);
  process.exit(1);
}
console.log(
  `  axe-core (real browser, incl. colour contrast): ${Object.keys(axeResults).length} scans, ${Object.values(axeResults).flat().length} violations`,
);
console.log(
  'PASSED: no horizontal overflow, no overlap, bounded panel, focus checks OK, axe clean.',
);
