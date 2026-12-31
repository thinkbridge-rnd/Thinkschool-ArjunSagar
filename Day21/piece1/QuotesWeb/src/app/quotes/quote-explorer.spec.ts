import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from './quote.model';
import { QuoteExplorer } from './quote-explorer';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { routes } from '../app.routes';
import { QuotesStore } from './quotes.store';
import { provideApiHttp } from '../http/provide-api-http';
import { signInForTest } from '../shared/sign-in-for-test';

const url = (page: number) => `/api/quotes?page=${page}&size=10`;
const makeQuotes = (count: number, start = 1): Quote[] =>
  Array.from({ length: count }, (_, i) => ({ id: start + i, author: `Author ${start + i}`, text: `Text number ${start + i}` }));

/**
 * Answers the first attempt and both retries of a GET. Only setInterval is faked: rxjs timers (the retry delays) run
 * on it, while Angular's zoneless scheduler keeps its real setTimeout.
 */
async function failEveryAttempt(fail: () => void, betweenAttempts: () => void = () => undefined) {
  vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
  try {
    fail();
    for (const delay of [500, 1000]) {
      await vi.advanceTimersByTimeAsync(delay - 1);
      betweenAttempts(); // still waiting: no new attempt and no error shown yet
      await vi.advanceTimersByTimeAsync(1);
      fail();
    }
  } finally {
    vi.useRealTimers();
  }
}

/** The explorer as the app shows it: routed at /quotes with the real routes, signed in (opening a quote needs that). */
async function setup() {
  TestBed.configureTestingModule({
    providers: [provideApiHttp(), provideHttpClientTesting(), provideRouter(routes, withComponentInputBinding())],
  });
  const http = TestBed.inject(HttpTestingController);
  signInForTest();
  const harness = await RouterTestingHarness.create();
  const cmp = await harness.navigateByUrl('/quotes', QuoteExplorer);
  const fixture = harness.fixture;
  const el = harness.routeNativeElement!;
  const store = harness.routeDebugElement!.injector.get(QuotesStore); // the explorer's own instance
  const text = () => el.textContent ?? '';
  const cards = () => el.querySelectorAll('li.card');
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === label) as HTMLButtonElement;
  const click = async (label: string) => {
    button(label).click();
    await fixture.whenStable();
  };
  const type = async (value: string) => {
    const input = el.querySelector('input')!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  /** Renders the first view, then answers the initial page-1 request. */
  const loadPage1 = async (quotes: Quote[]) => {
    await fixture.whenStable();
    http.expectOne(url(1)).flush(quotes);
    await fixture.whenStable();
  };
  return { fixture, http, el, cmp, store, text, cards, button, click, type, loadPage1 };
}

describe('QuoteExplorer — filteredQuotes computed', () => {
  const ada: Quote = { id: 1, author: 'Ada Lovelace', text: 'The Analytical Engine weaves algebraic patterns.' };
  const alan: Quote = { id: 2, author: 'Alan Turing', text: 'We can only see a short distance ahead.' };
  const grace: Quote = { id: 3, author: 'Grace Hopper', text: 'A ship in port is safe — as Ada knew.' };

  /** The list only changes through a response, so each new list is loaded. */
  async function setupLoaded(first: Quote[]) {
    const { store, http } = await setup();
    http.expectOne(url(1)).flush(first);
    const reloadWith = (quotes: Quote[]) => {
      store.load();
      http.expectOne(url(1)).flush(quotes);
    };
    return { store, reloadWith };
  }

  it('recomputes when only the quotes signal changes', async () => {
    const { store, reloadWith } = await setupLoaded([ada, alan]);
    store.search('ada');
    expect(store.filteredQuotes()).toEqual([ada]);
    reloadWith([ada, alan, grace]); // search term untouched
    expect(store.filteredQuotes()).toEqual([ada, grace]);
  });

  it('recomputes when only the search-term signal changes', async () => {
    const { store } = await setupLoaded([ada, alan, grace]); // quotes untouched from here on
    store.search('turing');
    expect(store.filteredQuotes()).toEqual([alan]);
    store.search('hopper');
    expect(store.filteredQuotes()).toEqual([grace]);
    store.search('');
    expect(store.filteredQuotes()).toEqual([ada, alan, grace]);
  });

  it('matches author and text case-insensitively and trims the term', async () => {
    const { store } = await setupLoaded([ada, alan, grace]);
    store.search('  ALAN TURING  ');
    expect(store.filteredQuotes()).toEqual([alan]); // by author
    store.search('  analytical ENGINE ');
    expect(store.filteredQuotes()).toEqual([ada]); // by text
    store.search('   ');
    expect(store.filteredQuotes()).toEqual([ada, alan, grace]); // whitespace only = no filter
  });
});

describe('QuoteExplorer — requests and states', () => {
  it('requests GET /api/quotes?page=1&size=10 and shows loading, then the quotes', async () => {
    const { http, fixture, el, cards, text } = await setup();
    await fixture.whenStable();
    const req = http.expectOne(url(1));
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('1');
    expect(req.request.params.get('size')).toBe('10');
    expect(el.querySelector('[aria-busy="true"]')).not.toBeNull();
    expect(cards().length).toBe(0);

    req.flush(makeQuotes(10));
    await fixture.whenStable();
    expect(el.querySelector('[aria-busy="true"]')).toBeNull();
    expect(cards().length).toBe(10);
    expect(text()).toContain('Author 1');
    expect(text()).toContain('10 quotes on this page');
    http.verify();
  });

  it('shows the empty state for an empty API response, not the no-matches state', async () => {
    const { http, text, cards, loadPage1 } = await setup();
    await loadPage1([]);
    expect(text()).toContain('No quotes yet');
    expect(text()).not.toContain('No matches');
    expect(cards().length).toBe(0);
    http.verify();
  });

  it('shows a distinct no-matches state with a working clear-search action', async () => {
    const { text, cards, click, type, loadPage1 } = await setup();
    await loadPage1(makeQuotes(3));
    await type('zzz');
    expect(text()).toContain('No matches on this page');
    expect(text()).not.toContain('No quotes yet');
    await click('Clear search');
    expect(cards().length).toBe(3);
  });

  it('shows an error, then Retry repeats the failed request and recovers', async () => {
    const { http, fixture, el, text, cards, click } = await setup();
    await fixture.whenStable();
    http.expectOne(url(1)).flush('boom', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    expect(el.querySelector('[role="alert"]')).not.toBeNull();
    expect(text()).toContain('HTTP 500');

    await click('Retry');
    http.expectOne(url(1)).flush(makeQuotes(2));
    await fixture.whenStable();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(cards().length).toBe(2);
  });

  it('destroying the explorer while a retry is pending cancels the retry timer', async () => {
    const { http, fixture } = await setup();
    await fixture.whenStable();
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    try {
      http.expectOne(url(1)).flush('x', { status: 502, statusText: 'Bad Gateway' });
      fixture.destroy();
      await vi.advanceTimersByTimeAsync(10_000);
      http.expectNone(url(1));
    } finally {
      vi.useRealTimers();
    }
  });

  it('reports an unreachable API (network error) and still recovers', async () => {
    const { http, fixture, text, cards, click } = await setup();
    await fixture.whenStable();
    await failEveryAttempt(() => http.expectOne(url(1)).error(new ProgressEvent('error')), () => {
      http.expectNone(url(1));
      expect(text()).not.toContain('could not be reached'); // still loading while retries are pending
    });
    await fixture.whenStable();
    expect(text()).toContain('could not be reached');
    await click('Retry');
    http.expectOne(url(1)).flush(makeQuotes(1));
    await fixture.whenStable();
    expect(cards().length).toBe(1);
  });
});

describe('QuoteExplorer — pagination', () => {
  it('moves Next and Previous with the right page params', async () => {
    const { http, fixture, text, button, click, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    expect(button('Previous').disabled).toBe(true);
    expect(button('Next').disabled).toBe(false);

    await click('Next');
    http.expectOne(url(2)).flush(makeQuotes(10, 11));
    await fixture.whenStable();
    expect(text()).toContain('Page 2');
    expect(text()).toContain('Author 11');
    expect(button('Previous').disabled).toBe(false);

    await click('Previous');
    http.expectOne(url(1)).flush(makeQuotes(10));
    await fixture.whenStable();
    expect(text()).toContain('Page 1');
  });

  it('disables Next on a short page', async () => {
    const { button, loadPage1 } = await setup();
    await loadPage1(makeQuotes(4));
    expect(button('Next').disabled).toBe(true);
  });

  it('handles an empty page after an exactly full last page, and can go back', async () => {
    const { http, fixture, text, button, click, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    http.expectOne(url(2)).flush([]);
    await fixture.whenStable();
    expect(text()).toContain('No quotes on page 2');
    expect(button('Next').disabled).toBe(true);

    await click('Back to page 1');
    http.expectOne(url(1)).flush(makeQuotes(10));
    await fixture.whenStable();
    expect(text()).toContain('Page 1');
  });

  it('does not claim a last page: an empty page can be followed by another empty page, and Back keeps working', async () => {
    const { http, fixture, text, button, click, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    http.expectOne(url(2)).flush(makeQuotes(10, 11));
    await fixture.whenStable();
    await click('Next');
    http.expectOne(url(3)).flush([]);
    await fixture.whenStable();
    expect(text()).toContain('No quotes on page 3');
    expect(text()).toContain('No quotes are available on this page. Return to an earlier page.');
    expect(text()).not.toContain('last one');

    // Quotes were deleted meanwhile: the preceding page is empty too.
    await click('Back to page 2');
    http.expectOne(url(2)).flush([]);
    await fixture.whenStable();
    expect(text()).toContain('No quotes on page 2');
    expect(text()).not.toContain('last one');
    expect(button('Back to page 1')).toBeTruthy(); // still able to keep going backwards

    await click('Back to page 1');
    http.expectOne(url(1)).flush(makeQuotes(10));
    await fixture.whenStable();
    expect(text()).toContain('Page 1');
  });

  it('keeps the committed page when a navigation fails, and Retry repeats the failed page', async () => {
    const { http, fixture, text, click, loadPage1, store } = await setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    await failEveryAttempt(() => http.expectOne(url(2)).flush('x', { status: 503, statusText: 'Unavailable' }));
    await fixture.whenStable();
    expect(store.page()).toBe(1); // displayed page not advanced
    expect(store.targetPage()).toBe(2); // failed target remembered
    expect(text()).toContain('Page 2'); // the toolbar names the page that failed

    await click('Retry');
    http.expectOne(url(2)).flush(makeQuotes(3, 11)); // repeats page 2, not page 1
    await fixture.whenStable();
    expect(store.page()).toBe(2);
  });
});

describe('QuoteExplorer — search, refresh, cancellation', () => {
  it('Refresh reloads the current page and keeps the search term', async () => {
    const { http, fixture, el, cards, text, click, type, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    await type('author 3');
    expect(cards().length).toBe(1);

    await click('Refresh');
    http.expectOne(url(1)).flush(makeQuotes(10));
    await fixture.whenStable();
    expect(el.querySelector('input')!.value).toBe('author 3');
    expect(cards().length).toBe(1);
    expect(text()).toContain('1 of 10 on this page match');
  });

  it('cancels a superseded request and shows only the latest response', async () => {
    const { http, fixture, cards, text, click } = await setup();
    await fixture.whenStable();
    const first = http.expectOne(url(1));

    await click('Refresh'); // supersedes the in-flight initial load
    expect(first.cancelled).toBe(true);
    const latest = http.match(url(1)).find((r: TestRequest) => !r.cancelled)!;
    latest.flush(makeQuotes(2));
    await fixture.whenStable();
    expect(cards().length).toBe(2);
    expect(text()).toContain('2 quotes on this page');
  });
});

describe('QuoteExplorer — matching count and document title (effect)', () => {
  it('keeps document.title in step with the matching count and page', async () => {
    const { http, fixture, click, type, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    expect(document.title).toBe('10 quotes · Page 1 · Quotes Explorer');

    await type('author 7');
    expect(document.title).toBe('1 quote · Page 1 · Quotes Explorer');

    await click('Next');
    http.expectOne(url(2)).flush(makeQuotes(2, 11));
    await fixture.whenStable();
    expect(document.title).toBe('0 quotes · Page 2 · Quotes Explorer'); // "author 7" matches nothing on page 2
  });

  it('reports loading for the requested page while a navigation is pending', async () => {
    const { http, fixture, click, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    expect(document.title).toBe('10 quotes · Page 1 · Quotes Explorer');

    await click('Next'); // page 2 requested, not answered yet
    expect(document.title).toBe('Loading quotes · Page 2 · Quotes Explorer');

    http.expectOne(url(2)).flush(makeQuotes(4, 11));
    await fixture.whenStable();
    expect(document.title).toBe('4 quotes · Page 2 · Quotes Explorer');
  });

  it('reports unavailable for the failed target page, then recovers through Retry', async () => {
    const { http, fixture, click, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    await failEveryAttempt(
      () => http.expectOne(url(2)).flush('x', { status: 503, statusText: 'Unavailable' }),
      () => expect(document.title).toBe('Loading quotes · Page 2 · Quotes Explorer'),
    );
    await fixture.whenStable();
    expect(document.title).toBe('Quotes unavailable · Page 2 · Quotes Explorer');

    await click('Retry');
    expect(document.title).toBe('Loading quotes · Page 2 · Quotes Explorer');
    http.expectOne(url(2)).flush(makeQuotes(3, 11));
    await fixture.whenStable();
    expect(document.title).toBe('3 quotes · Page 2 · Quotes Explorer');
  });
});

describe('QuoteExplorer — zoneless rendering', () => {
  it('runs without zone.js and renders signal updates through the normal scheduler', async () => {
    const { fixture, cards, loadPage1, store } = await setup();
    expect((globalThis as { Zone?: unknown }).Zone).toBeUndefined();
    await loadPage1(makeQuotes(5));
    expect(cards().length).toBe(5);

    store.search('author 2'); // no fixture.detectChanges()
    expect(cards().length).toBe(5); // not rendered synchronously...
    await fixture.whenStable(); // ...Angular scheduled the render itself
    expect(cards().length).toBe(1);
  });
});

describe('QuoteExplorer — quote detail panel', () => {
  const detailUrl = (id: number) => `/api/quotes/${id}`;
  const fetched = (id: number, text = `Fetched detail ${id}`): Quote => ({ id, author: `Author ${id}`, text });

  async function setupDetail() {
    const base = await setup();
    const { fixture, el } = base;
    const viewButton = (id: number) => el.querySelector<HTMLAnchorElement>(`a[data-quote-id="${id}"]`)!;
    const panel = () => el.querySelector('#quote-detail');
    const closeButton = () => el.querySelector<HTMLButtonElement>('button[aria-label="Close quote details"]')!;
    const heading = () => el.querySelector<HTMLElement>('#quote-detail-title');
    const search = () => el.querySelector<HTMLInputElement>('#quote-search')!;
    const open = async (id: number) => {
      viewButton(id).click();
      await fixture.whenStable();
      await fixture.whenStable(); // the panel's request is issued one change-detection pass after it is created
    };
    const pressEscape = (target: Element) => target.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    return { ...base, viewButton, panel, closeButton, heading, search, open, pressEscape };
  }

  it('selecting a card fetches GET /api/quotes/{id} and shows that response (not the list object) in a named region', async () => {
    const { http, fixture, el, cards, panel, viewButton, open, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(3);
    const req = http.expectOne(detailUrl(3));
    expect(req.request.method).toBe('GET');
    req.flush(fetched(3, 'Text that only the detail endpoint returned'));
    await fixture.whenStable();

    expect(panel()!.textContent).toContain('Text that only the detail endpoint returned');
    expect(panel()!.getAttribute('aria-labelledby')).toBe('quote-detail-title');
    expect(viewButton(3).getAttribute('aria-expanded')).toBe('true');
    expect(viewButton(4).getAttribute('aria-expanded')).toBe('false');
    expect(viewButton(3).getAttribute('aria-controls')).toBe('quote-detail'); // only the selected card points at the panel
    expect(viewButton(4).hasAttribute('aria-controls')).toBe(false);
    expect(el.querySelector('#quote-detail')).not.toBeNull(); // ...and the id it references exists
    expect(cards()[2].classList.contains('selected')).toBe(true);
    expect(cards().length).toBe(10); // the list is untouched
    expect(el.querySelector('[aria-busy="true"]')).toBeNull();
  });

  it('moves focus to the panel heading when a quote is selected, and does not refetch when it is selected again', async () => {
    const { http, fixture, heading, viewButton, open, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(3);
    http.expectOne(detailUrl(3)).flush(fetched(3));
    await fixture.whenStable();
    expect(document.activeElement).toBe(heading());

    viewButton(3).focus();
    await open(3);
    http.expectNone(detailUrl(3));
    expect(document.activeElement).toBe(heading());
  });

  it('rapid A then B: the request for A is cancelled and only B is ever shown', async () => {
    const { http, fixture, panel, open, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(1);
    const a = http.expectOne(detailUrl(1));
    await open(2);
    expect(a.cancelled).toBe(true);
    http.expectOne(detailUrl(2)).flush(fetched(2, 'Detail two'));
    await fixture.whenStable();
    expect(panel()!.textContent).toContain('Detail two');
    expect(panel()!.textContent).not.toContain('Fetched detail 1');
  });

  it('Close cancels the pending request and returns focus to the card that opened the panel', async () => {
    const { http, fixture, panel, viewButton, closeButton, open, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(2);
    const req = http.expectOne(detailUrl(2));

    closeButton().click();
    await fixture.whenStable();
    expect(req.cancelled).toBe(true);
    expect(panel()).toBeNull();
    expect(document.activeElement).toBe(viewButton(2));
  });

  it('search keeps the open panel; if the opening card is filtered out, closing falls back to the search box', async () => {
    const { http, fixture, cards, panel, heading, search, open, pressEscape, type, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(2);
    http.expectOne(detailUrl(2)).flush(fetched(2));
    await fixture.whenStable();

    await type('author 5'); // card 2 is no longer in the list
    expect(cards().length).toBe(1);
    expect(panel()).not.toBeNull(); // the panel is about one quote, not about the filter

    pressEscape(heading()!);
    await fixture.whenStable();
    expect(panel()).toBeNull();
    expect(document.activeElement).toBe(search());
  });

  it('Escape only closes the panel when pressed inside it', async () => {
    const { http, fixture, panel, search, open, pressEscape, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(2);
    http.expectOne(detailUrl(2)).flush(fetched(2));
    await fixture.whenStable();

    pressEscape(search());
    await fixture.whenStable();
    expect(panel()).not.toBeNull();
  });

  it('changing page closes the panel and cancels its pending request', async () => {
    const { http, fixture, panel, open, click, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(2);
    const req = http.expectOne(detailUrl(2));

    await click('Next');
    expect(req.cancelled).toBe(true);
    expect(panel()).toBeNull();
    http.expectOne(url(2)).flush(makeQuotes(3, 11));
    await fixture.whenStable();
    expect(panel()).toBeNull();
  });

  it('Refresh reloads the list and re-fetches the open quote', async () => {
    const { http, fixture, panel, open, click, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(2);
    http.expectOne(detailUrl(2)).flush(fetched(2, 'old text'));
    await fixture.whenStable();

    await click('Refresh');
    const listReq = http.expectOne(url(1));
    const detailReq = http.expectOne(detailUrl(2)); // exactly one detail request, for the selected id
    listReq.flush(makeQuotes(10));
    detailReq.flush(fetched(2, 'new text'));
    await fixture.whenStable();
    expect(panel()!.textContent).toContain('new text');
    expect(panel()!.textContent).not.toContain('old text');
  });

  it('a quote deleted before Refresh shows "no longer available"; closing falls back to the search box', async () => {
    const { http, fixture, el, cards, panel, search, open, click, closeButton, loadPage1 } = await setupDetail();
    await loadPage1(makeQuotes(10));
    await open(2);
    http.expectOne(detailUrl(2)).flush(fetched(2));
    await fixture.whenStable();

    await click('Refresh');
    http.expectOne(url(1)).flush(makeQuotes(10).filter((q) => q.id !== 2)); // quote 2 is gone
    http.expectOne(detailUrl(2)).flush('', { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(panel()!.textContent).toContain('This quote is no longer available');
    expect(cards().length).toBe(9);
    expect(el.querySelector('a[data-quote-id="2"]')).toBeNull();

    closeButton().click();
    await fixture.whenStable();
    expect(panel()).toBeNull();
    expect(document.activeElement).toBe(search());
  });
});

describe('QuoteExplorer — list and detail interleaving', () => {
  const detailUrl = (id: number) => `/api/quotes/${id}`;
  const serverError = { status: 500, statusText: 'Server Error' };
  const fetched = (id: number): Quote => ({ id, author: `Author ${id}`, text: `Fetched detail ${id}` });

  async function openOnPage1() {
    const ctx = await setup();
    await ctx.loadPage1(makeQuotes(10));
    ctx.el.querySelector<HTMLAnchorElement>('a[data-quote-id="2"]')!.click();
    await ctx.fixture.whenStable();
    await ctx.fixture.whenStable();
    return ctx;
  }

  it('the detail can resolve while the list reload is still pending, without disturbing either', async () => {
    const { http, fixture, el, cards, click } = await openOnPage1();
    http.expectOne(detailUrl(2)).flush(fetched(2));
    await fixture.whenStable();

    await click('Refresh');
    const listReq = http.expectOne(url(1));
    const detailReq = http.expectOne(detailUrl(2));
    detailReq.flush(fetched(2)); // detail answers first
    await fixture.whenStable();
    expect(el.querySelector('#quote-detail')!.textContent).toContain('Fetched detail 2');
    expect(el.querySelector('[aria-busy="true"]')).not.toBeNull(); // the list is still loading
    expect(cards().length).toBe(0);

    listReq.flush(makeQuotes(10)); // then the list
    await fixture.whenStable();
    expect(cards().length).toBe(10);
    expect(el.querySelector('#quote-detail')!.textContent).toContain('Fetched detail 2'); // panel intact
  });

  it('a detail error does not put the list into an error state', async () => {
    const { http, fixture, el, cards } = await openOnPage1();
    http.expectOne(detailUrl(2)).flush('x', serverError);
    await fixture.whenStable();
    const alerts = el.querySelectorAll('[role="alert"]');
    expect(alerts.length).toBe(1);
    expect(el.querySelector('#quote-detail')!.contains(alerts[0])).toBe(true);
    expect(cards().length).toBe(10);
  });

  it('a list error does not disturb a loaded detail panel, and list Retry does not refetch the detail', async () => {
    const { http, fixture, el, click } = await openOnPage1();
    http.expectOne(detailUrl(2)).flush(fetched(2));
    await fixture.whenStable();

    await click('Refresh');
    http.expectOne(url(1)).flush('x', serverError);
    http.expectOne(detailUrl(2)).flush(fetched(2));
    await fixture.whenStable();
    expect(el.querySelector('#quote-detail')!.textContent).toContain('Fetched detail 2');
    expect(el.querySelector('.message.error')).not.toBeNull(); // the LIST shows its own error

    await click('Retry'); // the list's Retry
    http.expectOne(url(1)).flush(makeQuotes(10));
    http.expectNone(detailUrl(2));
    await fixture.whenStable();
    expect(el.querySelector('#quote-detail')!.textContent).toContain('Fetched detail 2');
  });
});

describe('QuoteExplorer — after a quote is created elsewhere', () => {
  const detailUrl = (id: number) => `/api/quotes/${id}`;

  it('reloadAfterCreate re-requests the current page and keeps the page number, search term and open detail', async () => {
    const { http, fixture, cmp, el, click, type, loadPage1, store } = await setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    http.expectOne(url(2)).flush(makeQuotes(10, 11));
    await fixture.whenStable();
    await type('Author 15');
    el.querySelector<HTMLAnchorElement>('a[data-quote-id="15"]')!.click();
    await fixture.whenStable();
    await fixture.whenStable(); // the panel's request is issued one change-detection pass after it is created
    http.expectOne(detailUrl(15)).flush({ id: 15, author: 'Author 15', text: 'Text number 15' });
    await fixture.whenStable();
    expect(cmp.selectedId()).toBe(15);

    cmp.reloadAfterCreate();
    await fixture.whenStable();
    http.expectOne(url(2)).flush([...makeQuotes(10, 11)]);
    await fixture.whenStable();

    http.expectNone(url(1));
    expect(store.page()).toBe(2);
    expect(store.searchTerm()).toBe('Author 15');
    expect(cmp.selectedId()).toBe(15);
    expect(el.querySelector('app-quote-detail')).not.toBeNull();
    http.expectNone(detailUrl(15)); // the open detail is not re-fetched
  });

  it('reloadAfterCreate shows the new quote when it lands on the current page', async () => {
    const { http, fixture, cmp, cards, loadPage1 } = await setup();
    await loadPage1(makeQuotes(2));
    expect(cards().length).toBe(2);

    cmp.reloadAfterCreate();
    await fixture.whenStable();
    http.expectOne(url(1)).flush(makeQuotes(3));
    await fixture.whenStable();

    expect(cards().length).toBe(3);
  });

  it('openQuote opens the detail panel for a quote that is not on the current page, fetching it by id', async () => {
    const { http, fixture, cmp, el, loadPage1 } = await setup();
    await loadPage1(makeQuotes(10));

    cmp.openQuote(99);
    await fixture.whenStable();
    http.expectOne(detailUrl(99)).flush({ id: 99, author: 'New Author', text: 'Brand new.' });
    await fixture.whenStable();

    expect(cmp.selectedId()).toBe(99);
    expect(el.querySelector('app-quote-detail')?.textContent).toContain('Brand new.');
  });
});

describe('QuoteExplorer — presentation of long values', () => {
  const longAuthor = 'a'.repeat(200);
  const longText = 'b'.repeat(1000);

  it('keeps the complete 200-character author and 1000-character text in the DOM (CSS clamps; nothing is cut in code)', async () => {
    const { el, loadPage1 } = await setup();
    await loadPage1([{ id: 1, author: longAuthor, text: longText }]);

    expect(el.querySelector('li.card blockquote')!.textContent).toBe(longText);
    expect(el.querySelector('li.card .author-name')!.textContent).toBe(longAuthor);
    expect(el.querySelector('a[data-quote-id="1"]')!.getAttribute('aria-label')).toBe(`View details for quote 1 by ${longAuthor}`);
  });

  it('shows author initials in the avatar', async () => {
    const { el, loadPage1 } = await setup();
    await loadPage1([{ id: 1, author: 'Donald Knuth', text: 'T' }, { id: 2, author: longAuthor, text: 'T' }]);
    const avatars = Array.from(el.querySelectorAll('li.card .avatar')).map((a) => a.textContent?.trim());
    expect(avatars).toEqual(['DK', 'A']);
  });

  it('shows the detail placeholder only while no quote is selected', async () => {
    const { el, fixture, http, loadPage1 } = await setup();
    await loadPage1(makeQuotes(2));
    expect(el.querySelector('.detail-placeholder')?.textContent).toContain('View details');

    el.querySelector<HTMLAnchorElement>('a[data-quote-id="2"]')!.click();
    await fixture.whenStable();
    await fixture.whenStable();
    http.expectOne('/api/quotes/2').flush({ id: 2, author: 'Author 2', text: 'Text number 2' });
    await fixture.whenStable();

    expect(el.querySelector('.detail-placeholder')).toBeNull();
    expect(el.querySelector('app-quote-detail')).not.toBeNull();
  });
});

