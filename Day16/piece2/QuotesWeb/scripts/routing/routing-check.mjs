#!/usr/bin/env node
// Real-browser checks of routing, lazy loading, the guard, parameters, cancellation and View Transitions. Run by
// run-routing-check.sh. Every section has its own Chrome process and empty profile, with the HTTP cache disabled.
import { DETAIL, SIGNIN, runSections, sleep } from '../browser.mjs';

const loaded = (id) => `document.querySelector('.detail-body .id')?.textContent === 'Quote #${id}'`;

const sections = {
  async 'lazy-and-guard'(p) {
    await p.load('/quotes'); await p.cards(); await sleep(500);
    p.check('initial list: detail chunk not requested', p.chunk(DETAIL) === 0);
    p.check('initial list: no <link> preloads the detail chunk', !(await p.eval('document.head.innerHTML')).includes(DETAIL));
    p.notes.initialRequests = p.requests.map((r) => `${r.method} ${r.path} ${r.status}`);
    await p.shot('1-list-signed-out');
    await p.card(3); await p.until(`location.pathname === '/sign-in'`); await p.until(`document.activeElement.id === 'page-signin-email'`); await sleep(500);
    p.check('signed out, View details → /sign-in with the destination', (await p.url()) === '/sign-in?returnUrl=%2Fquotes%2F3', await p.url());
    p.check('blocked navigation: detail chunk not requested', p.chunk(DETAIL) === 0);
    p.check('blocked navigation: GET /api/quotes/3 not sent', p.detailCalls().length === 0);
    p.check('sign-in chunk loaded lazily', p.chunk(SIGNIN) === 1);
    await p.axe('/sign-in'); await p.shot('2-redirected');
    await p.load('/quotes/3'); await p.until(`location.pathname === '/sign-in'`); await sleep(400);
    p.check('signed out, direct URL → /sign-in; still no detail chunk or call', p.chunk(DETAIL) === 0 && p.detailCalls().length === 0);
    await p.signIn(); await p.until(loaded(3), 'quote 3');
    p.check('after signing in: back at /quotes/3', (await p.url()) === '/quotes/3');
    p.check('detail chunk requested exactly once, now', p.chunk(DETAIL) === 1);
    const call = p.detailCalls();
    p.check('one GET /api/quotes/3, 200, sent without a token (public endpoint)', call.length === 1 && call[0].path === '/api/quotes/3' && call[0].status === 200 && !call[0].auth, call);
    p.check('focus is on the panel heading', (await p.eval('document.activeElement.id')) === 'quote-detail-title');
    await p.cards(); await sleep(400); // settled: axe misreads colours while the arriving list is still fading in
    await p.axe('/quotes/3'); await p.shot('3-detail');
    await p.card(2); await p.until(loaded(2), 'quote 2');
    p.check('another quote: chunk not requested again', p.chunk(DETAIL) === 1);
    p.notes.chunks = { detail: DETAIL, signIn: SIGNIN };
  },
  async parameters(p) {
    await p.load('/quotes/abc'); await p.signIn(); await p.until(`document.querySelector('app-quote-detail')`);
    p.check('/quotes/abc typed in the address bar: explained after signing in', (await p.text('.detail-body')).startsWith('This is not a valid quote link'), await p.url());
    await p.axe('an invalid link'); await p.shot('1-invalid');
    for (const raw of ['0', '-1', '1.5', '1e0', '01', '+1', '%201', '2147483648', '99999999999', '%2F']) {
      await p.go(`/quotes/2`); await p.until(loaded(2), 'quote 2');
      const before = p.detailCalls().length;
      await p.go(`/quotes/${raw}`); await p.until(`document.querySelector('.detail-body .message-title')`, `invalid ${raw}`); await sleep(120);
      p.check(`/quotes/${raw}: "not a valid quote link", no request`, (await p.text('.message-title')) === 'This is not a valid quote link' && p.detailCalls().length === before);
    }
    for (const list of ['/quotes', '/quotes/', '/quotes//']) {
      await p.go('/quotes/2'); await p.until(loaded(2)); const before = p.detailCalls().length;
      await p.go(list); await p.until(`!document.querySelector('app-quote-detail')`); await sleep(120);
      p.check(`${list}: the list, no detail request`, p.detailCalls().length === before && (await p.eval(`document.querySelectorAll('li.card').length`)) === 10, await p.url());
    }
    for (const [id, what] of [[999, 'nonexistent'], [4, 'soft-deleted'], [2147483647, 'largest valid id, nonexistent']]) {
      await p.go('/quotes/2'); await p.until(loaded(2)); // so that the wait below cannot match the previous 404's message
      await p.go(`/quotes/${id}`); await p.until(`document.querySelector('.message-title')?.textContent.includes('no longer')`, `404 for ${id}`);
      const c = p.detailCalls().at(-1);
      p.check(`${what} (${id}): one real 404, "no longer available"`, c.path === `/api/quotes/${id}` && c.status === 404 && p.detailCalls().filter((r) => r.path === c.path).length === 1);
      if (id === 4) await p.shot('2-soft-deleted');
    }
    await p.load('/quotes/'); await p.cards();
    p.check('page load of /quotes/: the list, and GET /api/quotes/ is never sent', !p.requests.some((r) => r.path === '/api/quotes/'));
    await p.load('/nope/x'); p.check('unknown URL: Page not found', (await p.text('app-not-found h2')) === 'Page not found'); await p.axe('Page not found');
  },
  async cancellation(p) {
    await p.load('/quotes'); await p.headerSignIn(); await p.cards();
    // 1. The chunk is held back; signing out meanwhile must win.
    let held; const calls = [];
    let mode = 'hold';
    await p.intercept([`*/${DETAIL}`, '*/api/quotes/*'], (e) => {
      if (e.request.url.endsWith(DETAIL)) return (held = e);
      calls.push(e);
      if (mode === '503') return p.reply(e, 503, {});
      if (mode === 'pass') return p.pass(e);
    });
    await p.card(1); while (!held) await sleep(20);
    p.check('chunk pending: still at the list', (await p.url()) === '/quotes');
    await p.signOut(); await p.until(`!document.querySelector('.account')`); await p.pass(held); await sleep(700);
    p.check('sign-out while the chunk loads: the late chunk opens nothing, no request', (await p.url()) === '/quotes' && !(await p.text('app-quote-detail')) && calls.length === 0, await p.url());
    await p.headerSignIn();
    // 2. Rapid switching with every response held.
    for (const id of [1, 2, 3]) { await p.card(id); await p.untilRequest((r) => r.path === `/api/quotes/${id}`, id); }
    await sleep(200);
    const seen = p.detailCalls().map((r) => `${r.path} ${r.failed ?? 'pending'}`);
    p.check('rapid 1 → 2 → 3: requests 1 and 2 cancelled by the browser, 3 alive', seen.join() === '/api/quotes/1 canceled,/api/quotes/2 canceled,/api/quotes/3 pending', seen);
    await p.pass(calls.at(-1)); await p.until(loaded(3));
    // 3. Clicks in one task, before any navigation can finish.
    mode = 'pass';
    await p.eval(`for (const id of [1, 2, 6]) document.querySelector('a[data-quote-id="' + id + '"]').click()`); await p.until(loaded(6)); await sleep(300);
    p.check('three clicks in the same task: ends on the last quote', (await p.url()) === '/quotes/6' && (await p.eval(loaded(6))));
    // 4. Retry timers.
    const count = (id) => p.detailCalls().filter((r) => r.path === `/api/quotes/${id}`).length;
    mode = '503';
    await p.card(7); await p.untilRequest((r) => r.path === '/api/quotes/7' && r.status === 503, 7); await p.go('/quotes/abc');
    await p.until(`document.querySelector('.message-title')`); await sleep(2000);
    p.check('valid → invalid during a retry delay: no second attempt', count(7) === 1, count(7));
    await p.go('/quotes/8'); await p.untilRequest((r) => r.path === '/api/quotes/8' && r.status === 503, 8); await p.signOut(); await sleep(2000);
    p.check('sign-out during a retry delay: no second attempt, panel gone, URL /quotes', count(8) === 1 && (await p.url()) === '/quotes' && !(await p.text('app-quote-detail')), count(8));
    // 5. Pending request at sign-out.
    mode = 'hold'; await p.headerSignIn(); await p.card(9); await p.untilRequest((r) => r.path === '/api/quotes/9', 9); await p.signOut(); await sleep(300);
    p.check('sign-out during the request: cancelled', p.detailCalls().at(-1).failed === 'canceled');
  },
  async history(p) {
    await p.load('/quotes'); await p.cards();
    await p.click('nav.pagination button:last-child'); await p.until(`document.querySelector('a[data-quote-id="12"]')`);
    await p.eval(`(() => { const i = document.getElementById('quote-search'); i.value = 'sample quote number 1'; i.dispatchEvent(new Event('input')); })()`);
    const list = () => p.eval(`[...document.querySelectorAll('li.card a')].map((a) => a.dataset.quoteId).join()`);
    await sleep(100); const before = await list();
    await p.card(12); await p.signIn(); await p.until(loaded(12)); await p.cards();
    p.check('page 2 and the search survive the sign-in detour', (await list()) === before && (await p.eval(`document.getElementById('quote-search').value`)) === 'sample quote number 1', before);
    await p.card(13); await p.until(loaded(13));
    await p.eval('history.back()'); await p.until(loaded(12));
    p.check('Back: the previous quote', (await p.url()) === '/quotes/12');
    await p.eval('history.back()'); await p.until(`!document.querySelector('app-quote-detail')`); await sleep(100);
    p.check('Back again: the list (not /sign-in), focus on the card', (await p.url()) === '/quotes' && (await p.eval('document.activeElement.dataset.quoteId')) === '12');
    await p.eval('history.forward()'); await p.until(loaded(12)); p.check('Forward: quote 12', (await p.url()) === '/quotes/12');
    await p.eval(`document.querySelector('[aria-label="Close quote details"]').click()`); await p.until(`!document.querySelector('app-quote-detail')`); await sleep(100);
    p.check('Close: the list, focus on the card', (await p.eval('document.activeElement.dataset.quoteId')) === '12');
    await p.go('/quotes/12'); await p.until(loaded(12)); await p.shot('1-page2-detail');
    await p.send('Page.reload'); await p.until(`location.pathname === '/sign-in'`); await p.until(`document.getElementById('page-signin-email')`);
    p.check('browser reload: the in-memory session is gone; sign-in remembers the quote', (await p.url()) === '/sign-in?returnUrl=%2Fquotes%2F12');
    await p.signIn(); await p.until(loaded(12));
    // Real creation, then "View created quote".
    await p.click('.add-button');
    await p.eval(`(() => { const set = (id, v) => { const i = document.getElementById(id); i.value = v; i.dispatchEvent(new Event('input')); }; set('quote-author', 'Routing check'); set('quote-text', 'Created in the browser'); document.querySelector('.quote-form').requestSubmit(); })()`);
    await p.until(`[...document.querySelectorAll('dialog button')].some((b) => b.textContent.trim() === 'View created quote')`, 'creation');
    const post = p.requests.findLast((r) => r.method === 'POST' && r.path === '/api/quotes');
    p.check('creating a quote still works (201, with the token)', post.status === 201 && post.auth);
    await p.eval(`[...document.querySelectorAll('dialog button')].find((b) => b.textContent.trim() === 'View created quote').click()`); await p.until(loaded(26));
    p.check('View created quote: /quotes/26, dialog closed', (await p.url()) === '/quotes/26' && !(await p.eval(`!!document.querySelector('dialog[open]')`)));
  },
  async 'chunk-failure'(p) {
    await p.load('/quotes'); await p.headerSignIn(); await p.cards();
    let fail = true;
    await p.intercept([`*/${DETAIL}`], (e) => (fail ? p.send('Fetch.failRequest', { requestId: e.requestId, errorReason: 'ConnectionFailed' }) : p.pass(e)));
    await p.card(1); await p.until(`document.querySelector('main > [role="alert"]')`, 'the error message'); await p.shot('1-error');
    p.check('chunk download fails: reported, still at the list', (await p.url()) === '/quotes', await p.text('main > [role="alert"]'));
    fail = false; await p.click('main > [role="alert"] button');
    const recovered = await p.until(loaded(1)).then(() => true, () => false);
    p.check('Try again opens the quote without a page reload', recovered);
  },
  async transitions(p) {
    const spy = `(() => { const start = Document.prototype.startViewTransition; window.__vt = []; if (!start) return;
      Document.prototype.startViewTransition = function (cb) { const t = start.call(this, cb); const rec = { n: __vt.length + 1 }; __vt.push(rec);
        t.ready.then(() => { rec.ready = true; rec.animations = document.getAnimations().filter((a) => a.effect?.pseudoElement?.startsWith('::view-transition')).map((a) => a.effect.pseudoElement + ' ' + a.animationName + ' ' + a.effect.getTiming().duration + 'ms');
          if (window.__freeze) document.getAnimations().forEach((a) => { a.pause(); a.currentTime = 80; }); }, (e) => (rec.ready = e.name));
        t.finished.then(() => (rec.finished = true), (e) => (rec.finished = e.name)); return t; }; })()`;
    await p.send('Page.addScriptToEvaluateOnNewDocument', { source: spy });
    const last = async () => { await p.until(`__vt.at(-1)?.finished`, 'transition'); return p.eval('__vt.at(-1)'); };
    const has = (t, s) => t.animations.some((a) => a.startsWith(s));
    await p.load('/quotes'); await p.headerSignIn(); await p.cards();
    p.check('no transition for the initial navigation', (await p.eval('__vt.length')) === 0);
    await p.card(1); await p.until(loaded(1)); let t = await last(); p.notes.open = t;
    p.check('list → detail: a real transition ran; the panel slides in (detail-in, 200 ms)', t.ready === true && has(t, '::view-transition-new(quote-detail) detail-in 200ms'), t.animations);
    await p.card(2); await p.until(loaded(2)); t = await last(); p.notes.switch = t;
    p.check('detail → detail: old and new panel cross-fade', has(t, '::view-transition-old(quote-detail)') && has(t, '::view-transition-new(quote-detail)') && !has(t, '::view-transition-new(quote-detail) detail-in'), t.animations);
    await p.eval('history.back(); 1'); await p.until(loaded(1)); await last();
    await p.eval('history.back(); 1'); await p.until(`location.pathname === '/quotes'`); await sleep(50); t = await last(); p.notes.close = t;
    p.check('detail → list (Back): the panel slides out (detail-out)', has(t, '::view-transition-old(quote-detail) detail-out 200ms'), t.animations);
    await p.eval('window.__freeze = true'); await p.card(3); await p.until(`__vt.at(-1).ready`); await sleep(100); await p.shot('1-mid-transition');
    await p.eval('window.__freeze = false; document.getAnimations().forEach((a) => a.finish())'); await p.until(loaded(3));
    await p.eval(`for (const id of [1, 2, 6]) document.querySelector('a[data-quote-id="' + id + '"]').click()`); await p.until(loaded(6)); await last();
    await p.send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-reduced-motion', value: 'reduce' }] });
    const n = await p.eval('__vt.length');
    await p.card(1); await p.until(loaded(1)); t = await last(); p.notes.reducedMotion = t;
    p.check('reduced motion: list/detail change with no ::view-transition animation at all', (await p.eval('__vt.length')) === n + 1 && t.animations.length === 0, t.animations);
    await p.click('[aria-label="Close quote details"]'); await p.until(`!document.querySelector('app-quote-detail')`); t = await last();
    p.check('reduced motion: closing has none either', t.animations.length === 0, t.animations);
    await p.send('Emulation.setEmulatedMedia', { features: [] });
    await p.send('Page.addScriptToEvaluateOnNewDocument', { source: 'delete Document.prototype.startViewTransition' });
    await p.load('/quotes/3'); p.check('unsupported browser: API really absent', (await p.eval('typeof document.startViewTransition')) === 'undefined');
    await p.signIn(); await p.until(loaded(3)); await p.card(2); await p.until(loaded(2)); await p.eval('history.back()'); await p.until(loaded(3));
    p.check('unsupported browser: guard return, switching and Back all work', (await p.url()) === '/quotes/3');
  },
  async 'contract-change'(p) {
    // What the UI does if the API changed. The real API is not modified: the browser's responses are replaced.
    let change = 'none';
    await p.intercept(['*/api/quotes*'], (e) => {
      const { pathname } = new URL(e.request.url); const id = pathname.split('/')[3];
      const rows = [1, 2, 3].map((n) => ({ id: n, author: `Author ${n}`, text: `Text ${n}` }));
      const map = (q) => { if (change === 'renamed') { const { id: quoteId, ...rest } = q; return { quoteId, ...rest }; } return change === 'guid' ? { ...q, id: `0b9f3c1e-0000-4000-8000-00000000000${q.id}` } : q; };
      if (!id) return p.reply(e, 200, rows.map(map));
      return change === 'moved' ? p.reply(e, 404, { title: 'Not Found', status: 404 }) : p.reply(e, 200, map(rows[Number(id) - 1]));
    });
    const observe = async (label) => {
      p.console.length = 0; const from = p.requests.length;
      await p.load('/quotes'); await p.headerSignIn(); await sleep(400);
      const list = { list: await p.text('section.list-col .toolbar .summary'), cards: await p.eval(`document.querySelectorAll('li.card').length`), hrefs: await p.eval(`[...document.querySelectorAll('li.card a')].map((a) => a.getAttribute('href'))`), listErrors: [...new Set(p.console.map((c) => c.split('\n')[0].slice(0, 160)))] };
      if (list.cards) { await p.click('li.card a'); await sleep(500); }
      const clicked = { url: await p.url(), panel: await p.text('.detail-body') };
      await p.go('/quotes/2'); await sleep(600);
      const direct = { url: await p.url(), panel: await p.text('.detail-body') };
      const calls = p.requests.slice(from).filter((r) => r.path.startsWith('/api/quotes/')).map((r) => `${r.path} ${r.status}`);
      p.notes[label] = { ...list, clicked, direct, detailCalls: calls };
      await p.shot(label);
    };
    for (change of ['none', 'moved', 'renamed', 'guid']) await observe(change);
    p.console.length = 0;
    const { none, moved, renamed, guid } = p.notes;
    p.check('control: list, card and direct URL all show the quote', none.cards === 3 && none.clicked.panel.includes('Text 1') && none.direct.panel.includes('Text 2'));
    p.check('observations recorded in notes (asserted in contract-change.spec.ts)', !!moved && !!renamed && !!guid);
  },
};

await runSections(sections, 'routing-check', ['chunk-failure']);
