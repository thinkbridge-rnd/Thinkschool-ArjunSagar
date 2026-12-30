import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { EnvironmentInjector, createEnvironmentInjector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideApiHttp } from '../http/provide-api-http';
import { QuoteListState } from './quote-list-state';
import { Quote } from './quote.model';
import { QuotesStore } from './quotes.store';

const url = (page: number) => `/api/quotes?page=${page}&size=10`;
const makeQuotes = (count: number, start = 1): Quote[] =>
  Array.from({ length: count }, (_, i) => ({ id: start + i, author: `Author ${start + i}`, text: `Text ${start + i}` }));
const ids = (store: QuotesStore) => store.quotes().map((q) => q.id);
const unavailable = { status: 503, statusText: 'Unavailable' };
const serverError = { status: 500, statusText: 'Server Error' };

/** The store without any component: real interceptors, delayed answers under the test's control. */
function setup() {
  TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
  const http = TestBed.inject(HttpTestingController);
  /** What QuoteExplorer's `providers` do: a store whose life ends with its owner. */
  const createStore = () => {
    const injector = createEnvironmentInjector([QuotesStore], TestBed.inject(EnvironmentInjector));
    return { store: injector.get(QuotesStore), leavePage: () => injector.destroy() };
  };
  const loaded = (quotes = makeQuotes(10)) => {
    const created = createStore();
    created.store.load();
    http.expectOne(url(1)).flush(quotes);
    return created;
  };
  return { http, createStore, loaded };
}

/** Only setInterval is faked: rxjs timers (the interceptor's retry delays) run on it. */
const fakeRetryTimers = () => vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });

afterEach(() => {
  vi.useRealTimers();
  try {
    TestBed.inject(HttpTestingController).verify(); // no test may leave an unexpected request behind
  } finally {
    TestBed.resetTestingModule(); // so that one failure does not fail the tests after it
  }
});

describe('QuotesStore — states', () => {
  it('sends nothing until load(), then goes from loading to list', () => {
    const { http, createStore } = setup();
    const { store } = createStore();
    http.expectNone(url(1));
    store.load();
    expect(store.view()).toBe('loading');
    http.expectOne(url(1)).flush(makeQuotes(3));
    expect(store.view()).toBe('list');
    expect(ids(store)).toEqual([1, 2, 3]);
    expect([store.page(), store.targetPage(), store.errorMessage()]).toEqual([1, 1, '']);
  });

  it('tells an empty library from a search without matches', () => {
    const { http, loaded } = setup();
    const { store } = loaded([]);
    expect(store.view()).toBe('empty');
    store.search('ada');
    expect(store.view()).toBe('empty'); // still: there is nothing to match against

    store.load();
    http.expectOne(url(1)).flush(makeQuotes(2));
    expect(store.view()).toBe('noMatches');
    store.clearSearch();
    expect(store.view()).toBe('list');
  });

  it('error → Retry → list; the message exists only while the latest request has failed', () => {
    const { http, loaded } = setup();
    const { store } = loaded(makeQuotes(2));
    store.load();
    http.expectOne(url(1)).flush('x', serverError);
    expect(store.view()).toBe('error');
    expect(store.errorMessage()).toBe('The Quotes API responded with an error (HTTP 500).');

    store.load();
    expect([store.view(), store.errorMessage()]).toEqual(['loading', '']);
    http.expectOne(url(1)).flush(makeQuotes(2));
    expect(store.view()).toBe('list');
  });

  it('filters by author or text, ignoring case and surrounding spaces, without a request', () => {
    const { loaded } = setup();
    const { store } = loaded([
      { id: 1, author: 'Ada Lovelace', text: 'Engine' },
      { id: 2, author: 'Alan Turing', text: 'about ADA' },
      { id: 3, author: 'Grace Hopper', text: 'Ship' },
    ]);
    store.search('  ada ');
    expect(store.filteredQuotes().map((q) => q.id)).toEqual([1, 2]);
    expect([store.matchCount(), store.hasSearch()]).toEqual([2, true]);
    expect(ids(store)).toEqual([1, 2, 3]); // the loaded page itself is not filtered
  });
});

describe('QuotesStore — pages', () => {
  it('commits the page together with its quotes, only when the response arrives', () => {
    const { http, loaded } = setup();
    const { store } = loaded();
    expect(store.nextPage()).toBe(true);
    expect([store.targetPage(), store.page(), ids(store)[0]]).toEqual([2, 1, 1]);
    http.expectOne(url(2)).flush(makeQuotes(4, 11));
    expect([store.targetPage(), store.page(), ids(store)[0]]).toEqual([2, 2, 11]);
  });

  it('a failed page keeps the loaded page and its quotes; Retry asks for the failed page, not the loaded one', () => {
    const { http, loaded } = setup();
    const { store } = loaded();
    store.nextPage();
    http.expectOne(url(2)).flush('x', serverError);
    expect([store.view(), store.targetPage(), store.page(), ids(store)[0]]).toEqual(['error', 2, 1, 1]);

    store.load();
    http.expectOne(url(2)).flush(makeQuotes(4, 11));
    expect([store.view(), store.page(), ids(store)[0]]).toEqual(['list', 2, 11]);
  });

  it('ignores page changes that are not possible, reports that, and requests nothing', () => {
    const { http, loaded } = setup();
    const { store } = loaded(makeQuotes(9)); // a short page: nothing after it
    expect([store.nextPage(), store.previousPage()]).toEqual([false, false]);
    expect([store.view(), store.targetPage()]).toEqual(['list', 1]);

    store.load();
    expect([store.nextPage(), store.previousPage()]).toEqual([false, false]); // pending
    http.expectOne(url(1)).flush('x', serverError);
    expect([store.nextPage(), store.previousPage()]).toEqual([false, false]); // failed
  });

  it('two Next in a row move one page: the second is ignored while the first is pending', () => {
    const { http, loaded } = setup();
    const { store } = loaded();
    expect([store.nextPage(), store.nextPage()]).toEqual([true, false]);
    http.expectOne(url(2)).flush(makeQuotes(10, 11));
    expect(store.page()).toBe(2);
  });

  it('exactly ten quotes: page 2 may be offered and turn out empty; Previous leads back', () => {
    const { http, loaded } = setup();
    const { store } = loaded();
    store.nextPage();
    http.expectOne(url(2)).flush([]);
    expect([store.view(), store.canGoNext(), store.canGoPrevious()]).toEqual(['empty', false, true]);
    expect(store.previousPage()).toBe(true);
    http.expectOne(url(1)).flush(makeQuotes(10));
    expect(store.page()).toBe(1);
  });
});

describe('QuotesStore — concurrent updates', () => {
  it('a newer load supersedes a pending one: the old subscription is cancelled and only the new answer is stored', () => {
    const { http, createStore } = setup();
    const { store } = createStore();
    store.load();
    const old = http.expectOne(url(1));
    store.load();
    const latest = http.match(url(1)).find((r) => !r.cancelled)!;
    expect(old.cancelled).toBe(true);
    expect(store.view()).toBe('loading');
    latest.flush(makeQuotes(2));
    expect(ids(store)).toEqual([1, 2]);
  });

  it('several loads close together: one stays alive, and loading ends once, with its answer', () => {
    const { http, loaded } = setup();
    const { store } = loaded(makeQuotes(1));
    const sent: TestRequest[] = [];
    for (let i = 0; i < 3; i++) {
      store.load();
      sent.push(...http.match(url(1)).filter((r) => !sent.includes(r)));
    }
    expect(sent.map((r) => r.cancelled)).toEqual([true, true, false]);
    expect(store.view()).toBe('loading');
    sent[2].flush(makeQuotes(4));
    expect([store.view(), store.quotes().length]).toEqual(['list', 4]);
  });

  it('a load while page 2 is pending asks for page 2 again, not for the page still displayed', () => {
    const { http, loaded } = setup();
    const { store } = loaded();
    store.nextPage();
    const first = http.expectOne(url(2));
    store.load(); // e.g. a quote was created meanwhile
    expect(first.cancelled).toBe(true);
    http.expectOne((r) => r.urlWithParams === url(2)).flush(makeQuotes(1, 11));
    expect([store.page(), ids(store)]).toEqual([2, [11]]);
  });

  it('a load while a retry is waiting drops the timer: one new request now, nothing later', async () => {
    const { http, createStore } = setup();
    const { store } = createStore();
    fakeRetryTimers();
    store.load();
    http.expectOne(url(1)).flush('x', unavailable);
    expect(store.view()).toBe('loading'); // a retry is due in 500 ms

    store.load();
    http.expectOne(url(1)).flush(makeQuotes(2));
    expect(store.view()).toBe('list');
    await vi.advanceTimersByTimeAsync(10_000);
    http.expectNone(url(1));
    expect(ids(store)).toEqual([1, 2]);
  });

  it('a search typed during a request filters what that request loads, without a second request', () => {
    const { http, createStore } = setup();
    const { store } = createStore();
    store.load();
    store.search('author 2');
    expect(store.view()).toBe('loading');
    http.expectOne(url(1)).flush(makeQuotes(10));
    expect(store.filteredQuotes().map((q) => q.id)).toEqual([2]);
  });
});

describe('QuotesStore — lifetime', () => {
  it('leaving the page cancels the pending request', () => {
    const { http, createStore } = setup();
    const { store, leavePage } = createStore();
    store.load();
    const request = http.expectOne(url(1));
    leavePage();
    expect(request.cancelled).toBe(true);
  });

  it('leaving the page cancels a waiting retry', async () => {
    const { http, createStore } = setup();
    const { store, leavePage } = createStore();
    fakeRetryTimers();
    store.load();
    http.expectOne(url(1)).flush('x', unavailable);
    leavePage();
    await vi.advanceTimersByTimeAsync(10_000);
    http.expectNone(url(1));
  });

  it('a new visit starts loading, without the old quotes, at the same page and search', () => {
    const { http, loaded, createStore } = setup();
    const first = loaded();
    first.store.nextPage();
    http.expectOne(url(2)).flush(makeQuotes(10, 11));
    first.store.search('author 1');
    first.leavePage();

    const { store } = createStore();
    store.load();
    expect([store.view(), store.quotes(), store.targetPage(), store.searchTerm()]).toEqual(['loading', [], 2, 'author 1']);
    http.expectOne(url(2)).flush(makeQuotes(1, 12));
    expect([store.page(), ids(store)]).toEqual([2, [12]]);
  });
});

describe('QuotesStore — encapsulation', () => {
  it('exposes no writable signal at runtime', () => {
    const { loaded } = setup();
    const { store } = loaded();
    const position = TestBed.inject(QuoteListState);
    const exposed = [
      store.quotes, store.page, store.targetPage, store.searchTerm, store.status, store.errorMessage, store.filteredQuotes,
      store.matchCount, store.hasSearch, store.canGoPrevious, store.canGoNext, store.view, position.targetPage, position.searchTerm,
    ];
    for (const s of exposed) expect('set' in s || 'update' in s).toBe(false);
  });

  it('does not compile when a consumer changes quotes in place (compile-time only: readonly types are not frozen objects)', () => {
    setup(); // for the shared afterEach
    // Never run; the test build type-checks it, and an unused @ts-expect-error is itself an error.
    const attempts = (store: QuotesStore) => {
      // @ts-expect-error readonly array
      store.quotes().push({ id: 1, author: '', text: '' });
      // @ts-expect-error readonly array
      store.quotes()[0] = store.quotes()[1];
      // @ts-expect-error readonly array
      store.filteredQuotes().push({ id: 1, author: '', text: '' });
      // @ts-expect-error readonly array
      store.filteredQuotes().sort();
      // @ts-expect-error readonly property
      store.quotes()[0].id = 2;
      // @ts-expect-error readonly property
      store.quotes()[0].author = 'changed';
      // @ts-expect-error readonly property
      store.quotes()[0].text = 'changed';
      // @ts-expect-error readonly property
      store.filteredQuotes()[0].id = 2;
      // @ts-expect-error readonly property
      store.filteredQuotes()[0].author = 'changed';
      // @ts-expect-error readonly property
      store.filteredQuotes()[0].text = 'changed';
      // @ts-expect-error not assignable to a mutable array
      const all: Quote[] = store.quotes();
      // @ts-expect-error not assignable to a mutable array
      const filtered: Quote[] = store.filteredQuotes();
      // @ts-expect-error read-only signal
      store.page.set(3);
      return [all, filtered];
    };
    expect(attempts).toBeTypeOf('function');
  });
});
