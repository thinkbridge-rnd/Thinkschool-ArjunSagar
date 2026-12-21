import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from './quote.model';
import { QuoteExplorer } from './quote-explorer';

const url = (page: number) => `/api/quotes?page=${page}&size=10`;
const makeQuotes = (count: number, start = 1): Quote[] =>
  Array.from({ length: count }, (_, i) => ({ id: start + i, author: `Author ${start + i}`, text: `Text number ${start + i}` }));

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(QuoteExplorer);
  const http = TestBed.inject(HttpTestingController);
  const el = fixture.nativeElement as HTMLElement;
  const cmp = fixture.componentInstance;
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
  return { fixture, http, el, cmp, text, cards, button, click, type, loadPage1 };
}

describe('QuoteExplorer — filteredQuotes computed', () => {
  const ada: Quote = { id: 1, author: 'Ada Lovelace', text: 'The Analytical Engine weaves algebraic patterns.' };
  const alan: Quote = { id: 2, author: 'Alan Turing', text: 'We can only see a short distance ahead.' };
  const grace: Quote = { id: 3, author: 'Grace Hopper', text: 'A ship in port is safe — as Ada knew.' };

  it('recomputes when only the quotes signal changes', () => {
    const { cmp } = setup();
    cmp.searchTerm.set('ada');
    cmp.quotes.set([ada, alan]);
    expect(cmp.filteredQuotes()).toEqual([ada]);
    cmp.quotes.set([ada, alan, grace]); // search term untouched
    expect(cmp.filteredQuotes()).toEqual([ada, grace]);
  });

  it('recomputes when only the search-term signal changes', () => {
    const { cmp } = setup();
    cmp.quotes.set([ada, alan, grace]); // quotes untouched from here on
    cmp.searchTerm.set('turing');
    expect(cmp.filteredQuotes()).toEqual([alan]);
    cmp.searchTerm.set('hopper');
    expect(cmp.filteredQuotes()).toEqual([grace]);
    cmp.searchTerm.set('');
    expect(cmp.filteredQuotes()).toEqual([ada, alan, grace]);
  });

  it('matches author and text case-insensitively and trims the term', () => {
    const { cmp } = setup();
    cmp.quotes.set([ada, alan, grace]);
    cmp.searchTerm.set('  ALAN TURING  ');
    expect(cmp.filteredQuotes()).toEqual([alan]); // by author
    cmp.searchTerm.set('  analytical ENGINE ');
    expect(cmp.filteredQuotes()).toEqual([ada]); // by text
    cmp.searchTerm.set('   ');
    expect(cmp.filteredQuotes()).toEqual([ada, alan, grace]); // whitespace only = no filter
  });
});

describe('QuoteExplorer — requests and states', () => {
  it('requests GET /api/quotes?page=1&size=10 and shows loading, then the quotes', async () => {
    const { http, fixture, el, cards, text } = setup();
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
    const { http, text, cards, loadPage1 } = setup();
    await loadPage1([]);
    expect(text()).toContain('No quotes yet');
    expect(text()).not.toContain('No matches');
    expect(cards().length).toBe(0);
    http.verify();
  });

  it('shows a distinct no-matches state with a working clear-search action', async () => {
    const { text, cards, click, type, loadPage1 } = setup();
    await loadPage1(makeQuotes(3));
    await type('zzz');
    expect(text()).toContain('No matches on this page');
    expect(text()).not.toContain('No quotes yet');
    await click('Clear search');
    expect(cards().length).toBe(3);
  });

  it('shows an error, then Retry repeats the failed request and recovers', async () => {
    const { http, fixture, el, text, cards, click } = setup();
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

  it('reports an unreachable API (network error) and still recovers', async () => {
    const { http, fixture, text, cards, click } = setup();
    await fixture.whenStable();
    http.expectOne(url(1)).error(new ProgressEvent('error'));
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
    const { http, fixture, text, button, click, loadPage1 } = setup();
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
    const { button, loadPage1 } = setup();
    await loadPage1(makeQuotes(4));
    expect(button('Next').disabled).toBe(true);
  });

  it('handles an empty page after an exactly full last page, and can go back', async () => {
    const { http, fixture, text, button, click, loadPage1 } = setup();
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
    const { http, fixture, text, button, click, loadPage1 } = setup();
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
    const { http, fixture, cmp, text, click, loadPage1 } = setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    http.expectOne(url(2)).flush('x', { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    expect(cmp.page()).toBe(1); // displayed page not advanced
    expect(cmp.targetPage()).toBe(2); // failed target remembered
    expect(text()).toContain('Page 2'); // the toolbar names the page that failed

    await click('Retry');
    http.expectOne(url(2)).flush(makeQuotes(3, 11)); // repeats page 2, not page 1
    await fixture.whenStable();
    expect(cmp.page()).toBe(2);
  });
});

describe('QuoteExplorer — search, refresh, cancellation', () => {
  it('Refresh reloads the current page and keeps the search term', async () => {
    const { http, fixture, el, cards, text, click, type, loadPage1 } = setup();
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
    const { http, fixture, cards, text, click } = setup();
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
    const { http, fixture, click, type, loadPage1 } = setup();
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
    const { http, fixture, click, loadPage1 } = setup();
    await loadPage1(makeQuotes(10));
    expect(document.title).toBe('10 quotes · Page 1 · Quotes Explorer');

    await click('Next'); // page 2 requested, not answered yet
    expect(document.title).toBe('Loading quotes · Page 2 · Quotes Explorer');

    http.expectOne(url(2)).flush(makeQuotes(4, 11));
    await fixture.whenStable();
    expect(document.title).toBe('4 quotes · Page 2 · Quotes Explorer');
  });

  it('reports unavailable for the failed target page, then recovers through Retry', async () => {
    const { http, fixture, click, loadPage1 } = setup();
    await loadPage1(makeQuotes(10));
    await click('Next');
    http.expectOne(url(2)).flush('x', { status: 503, statusText: 'Unavailable' });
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
    const { fixture, cmp, cards, loadPage1 } = setup();
    expect((globalThis as { Zone?: unknown }).Zone).toBeUndefined();
    await loadPage1(makeQuotes(5));
    expect(cards().length).toBe(5);

    cmp.searchTerm.set('author 2'); // no fixture.detectChanges()
    expect(cards().length).toBe(5); // not rendered synchronously...
    await fixture.whenStable(); // ...Angular scheduled the render itself
    expect(cards().length).toBe(1);
  });
});
