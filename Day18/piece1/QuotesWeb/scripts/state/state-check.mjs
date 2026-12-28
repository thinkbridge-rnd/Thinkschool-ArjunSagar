#!/usr/bin/env node
// Real-browser checks of the list state (QuotesStore) against the PRODUCTION build and the REAL API, starting from an empty
// library. Run with CHECK=state scripts/routing/run-routing-check.sh.
//
// "Held" answers are the API's own: Chrome pauses them after the server has answered and before the page sees them, so a
// held answer really is older than whatever is created afterwards. Only 500/503 answers are made up.
import { runSections, sleep } from '../browser.mjs';

const LIST = (page) => `/api/quotes?page=${page}&size=10`;
const summary = `document.querySelector('.list-col .summary').textContent.replace(/\\s+/g, ' ').trim()`;
const ids = `[...document.querySelectorAll('li.card a')].map((a) => +a.dataset.quoteId).join()`;
const skeleton = `!!document.querySelector('.list-col [aria-busy="true"]')`;
const button = (label) => `[...document.querySelectorAll('button')].find((b) => b.textContent.trim() === '${label}')`;

const sections = {
  async store(p) {
    let mode = 'pass';
    const held = [];
    p.onPaused = async (e) => {
      if (e.request.method !== 'GET') return p.pass(e);
      if (mode === 'hold') return held.push(e);
      if (mode === '500' || mode === '503') return p.reply(e, Number(mode), {});
      return p.pass(e);
    };
    await p.send('Fetch.enable', { patterns: [{ urlPattern: '*/api/quotes\\?*', requestStage: 'Response' }] });
    const lists = () => p.requests.filter((r) => r.method === 'GET' && r.path.startsWith('/api/quotes?'));
    const untilHeld = async (n) => { for (let i = 0; i < 300 && held.length < n; i++) await sleep(20); if (held.length < n) throw new Error(`expected ${n} held answers, got ${held.length}`); };
    /** Lets every held answer go, oldest first. The browser refuses one whose request the page has cancelled. */
    const release = async () => { mode = 'pass'; const out = []; for (const e of held.splice(0)) out.push(await p.pass(e).then(() => 'delivered', () => 'gone')); return out; };
    const body = async (e) => JSON.parse(Buffer.from((await p.send('Fetch.getResponseBody', { requestId: e.requestId })).body, 'base64').toString()).map((q) => q.id).join();
    const press = (label) => p.eval(`${button(label)}.click()`);
    const search = (term) => p.eval(`(() => { const i = document.getElementById('quote-search'); i.value = ${JSON.stringify(term)}; i.dispatchEvent(new Event('input')); })()`);
    const create = async (author) => {
      const n = p.requests.filter((r) => r.method === 'POST' && r.path === '/api/quotes' && r.status === 201).length;
      await p.eval(`(() => { const set = (id, v) => { const i = document.getElementById(id); i.value = v; i.dispatchEvent(new Event('input')); };
        set('quote-author', ${JSON.stringify(author)}); set('quote-text', 'Created through the form'); document.querySelector('.quote-form').requestSubmit(); })()`);
      for (let i = 0; i < 300; i++) { if (p.requests.filter((r) => r.method === 'POST' && r.path === '/api/quotes' && r.status === 201).length > n) return; await sleep(20); }
      throw new Error(`creating ${author} did not finish`);
    };
    const shows = (list, what) => p.until(`${ids} === '${list}' && !(${skeleton})`, what ?? `quotes ${list}`);

    // 1. Loading, then an empty library.
    mode = 'hold'; await p.load('/quotes'); await untilHeld(1); await sleep(100);
    p.check('loading: skeleton, summary and title say so', (await p.eval(skeleton)) && (await p.eval(summary)) === 'Loading quotes… · Page 1' && (await p.eval('document.title')).startsWith('Loading quotes'));
    await p.shot('1-loading');
    p.check('the real API answers an empty library with []', (await body(held[0])) === '');
    await release(); await p.until(`document.querySelector('.message h2')?.textContent === 'No quotes yet'`);
    await search('ada'); await sleep(100);
    p.check('empty library: "No quotes yet", also while searching', (await p.text('.message h2')) === 'No quotes yet');
    await search(''); await p.axe('the empty library'); await p.shot('2-empty');

    // 2. A creation while an older list answer ([]) is on its way.
    await p.headerSignIn();
    mode = 'hold'; await press('Refresh'); await untilHeld(1);
    await p.click('.add-button'); await create('First quote'); await untilHeld(2);
    p.check('creation during a list request: the older real answer lacks the quote, the newer has it', (await body(held[1])) === '1' && lists().at(-2).failed === 'canceled', lists().slice(-2));
    p.check('until the newer answer arrives: still loading, created quote not inserted', (await p.eval(skeleton)) && (await p.eval(ids)) === '');
    p.notes.creationRelease = await release(); await shows('1'); await sleep(300);
    p.check('result: quote 1, not overwritten by the older answer', (await p.eval(ids)) === '1');

    // 3. Two creations close together, across the page boundary.
    for (let n = 2; n <= 9; n++) { await create(`Author ${n}`); await shows(Array.from({ length: n }, (_, i) => i + 1).join()); }
    mode = 'hold'; await create('Author 10'); await untilHeld(1); await create('AAA sorts first by name'); await untilHeld(2);
    p.check('two creations close together: the first reload was cancelled, the list is still loading', lists().at(-2).failed === 'canceled' && !lists().at(-1).failed && (await p.eval(skeleton)));
    await release(); await shows('1,2,3,4,5,6,7,8,9,10');
    p.check('11 quotes: quote 11 ("AAA…") is not on page 1, because the API orders by id', (await p.eval(ids)) === '1,2,3,4,5,6,7,8,9,10' && (await p.eval(summary)) === '10 quotes on this page · Page 1');
    await p.click('[aria-label="Close add quote panel"]'); await sleep(100); await p.shot('3-page-1-after-creating-11');
    await press('Next'); await shows('11');
    p.check('Next: quote 11 is on page 2', (await p.eval(summary)) === '1 quote on this page · Page 2'); await p.shot('4-created-quote-on-page-2');
    await press('Previous'); await shows('1,2,3,4,5,6,7,8,9,10');

    // 4. Refresh during a request.
    mode = 'hold'; let from = lists().length;
    await press('Refresh'); await untilHeld(1); await press('Refresh'); await untilHeld(2); await press('Refresh'); await untilHeld(3);
    const three = lists().slice(from).map((r) => r.failed ?? 'alive');
    p.check('three Refresh clicks: the first two requests cancelled, the last alive', three.join() === 'canceled,canceled,alive', three);
    // 5. Search typed during that request.
    await search('author 1'); p.check('search while loading: sends nothing, still loading', lists().length === from + 3 && (await p.eval(skeleton)));
    await release(); await shows('10');
    p.check('the filter applies to what then loads', (await p.eval(summary)) === '1 of 10 on this page match · Page 1', await p.eval(summary));
    await search('zzz'); await p.until(`document.querySelector('.message h2')?.textContent === 'No matches on this page'`);
    p.check('no matches is not "empty": it offers Clear search', !!(await p.eval(`!!${button('Clear search')}`))); await p.shot('5-no-matches');
    await press('Clear search'); await shows('1,2,3,4,5,6,7,8,9,10');

    // 6. A failed page, and Retry.
    mode = '500'; await press('Next'); await p.until(`document.querySelector('.list-col [role="alert"]')`);
    p.check('page 2 fails: error for page 2, no old quotes shown', (await p.eval(summary)) === 'Quotes unavailable · Page 2' && (await p.eval(ids)) === ''); await p.axe('the error state'); await p.shot('6-error-page-2');
    mode = 'pass'; await press('Retry'); await shows('11');
    p.check('Retry repeats page 2', lists().at(-1).path === LIST(2)); await press('Previous'); await shows('1,2,3,4,5,6,7,8,9,10');

    // 7. Refresh and creation while an automatic retry is waiting (due 500 ms after a 503).
    const during503 = async (act) => { mode = '503'; from = lists().length; await press('Refresh'); await p.until('true'); for (let i = 0; i < 200 && lists().at(-1).status !== 503; i++) await sleep(5);
      mode = 'pass'; await act(); await shows('1,2,3,4,5,6,7,8,9,10'); await sleep(2500); return lists().slice(from).map((r) => r.status).join(); };
    let seen = await during503(() => press('Refresh')); p.check('Refresh while a retry waits: 503, one new 200, the old retry never sent', seen === '503,200', seen);
    seen = await during503(() => create('Author 12')); p.check('creation while a retry waits: 503, one new 200, the old retry never sent', seen === '503,200', seen);
    mode = '503'; from = lists().length; await press('Refresh'); await sleep(900); mode = 'pass'; await shows('1,2,3,4,5,6,7,8,9,10');
    p.check('left alone, a 503 is still retried automatically', lists().slice(from).map((r) => r.status).join().endsWith('503,200'), lists().slice(from).map((r) => r.status));

    // 8. Leaving and coming back.
    await press('Next'); await shows('11,12'); await search('author');
    mode = 'hold'; await press('Refresh'); await untilHeld(1); from = lists().length;
    await p.go('/nope'); await p.until(`document.querySelector('app-not-found')`); await sleep(200);
    p.check('leaving during a request cancels it', lists().at(-1).failed === 'canceled'); held.length = 0;
    await sleep(500); p.check('nothing is requested while away', lists().length === from);
    mode = 'hold'; await p.eval('history.back()'); await untilHeld(1); await sleep(100);
    p.check('back: loading, not the old quotes', (await p.eval(skeleton)) && (await p.eval(ids)) === '');
    await release(); await shows('12');
    p.check('back: one fresh request for the same page; search kept', lists().length === from + 1 && lists().at(-1).path === LIST(2) && (await p.eval(`document.getElementById('quote-search').value`)) === 'author');
    mode = '503'; await press('Refresh'); for (let i = 0; i < 200 && lists().at(-1).status !== 503; i++) await sleep(5);
    from = lists().length; await p.go('/nope'); await p.until(`document.querySelector('app-not-found')`); await sleep(2500);
    p.check('leaving while a retry waits: it is never sent', lists().length === from);
    mode = 'pass'; await p.eval('history.back()'); await shows('12'); await search(''); await press('Previous'); await shows('1,2,3,4,5,6,7,8,9,10');

    // 9. Page changes and the open quote.
    await p.card(3); await p.until(`document.querySelector('.detail-body .id')?.textContent === 'Quote #3'`);
    from = lists().length; await p.eval(`${button('Refresh')}.click(); ${button('Next')}.click()`); await sleep(100); await shows('1,2,3,4,5,6,7,8,9,10');
    p.check('Next ignored during a Refresh: page 2 not requested, quote 3 stays open', !lists().slice(from).some((r) => r.path === LIST(2)) && (await p.url()) === '/quotes/3');
    await press('Next'); await shows('11,12');
    p.check('Next accepted: page 2, the quote is closed', (await p.url()) === '/quotes' && !(await p.text('app-quote-detail')));
    p.notes.listRequests = lists().map((r) => `${r.path} ${r.failed ?? r.status}`);
  },
};
await runSections(sections, 'state-check');
