import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ErrorHandler } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { App } from './app';
import { routes } from './app.routes';
import { provideApiHttp } from './http/provide-api-http';
import { installDialogShim } from './shared/dialog-shim';
import { signInForTest } from './shared/sign-in-for-test';

/**
 * What this UI does if the API contract changed. The API itself is untouched; only the test's responses differ. These
 * tests document the coupling to GET /api/quotes, GET /api/quotes/{id} and the fields of a quote. They do not say the behaviour is desirable.
 */
async function openApp(url: string, list: unknown[]) {
  installDialogShim();
  TestBed.configureTestingModule({
    providers: [provideApiHttp(), provideHttpClientTesting(), provideRouter(routes, withComponentInputBinding())],
  });
  const http = TestBed.inject(HttpTestingController);
  signInForTest();
  const fixture = TestBed.createComponent(App);
  const router = TestBed.inject(Router);
  await router.navigateByUrl(url);
  await fixture.whenStable();
  http.expectOne('/api/quotes?page=1&size=10').flush(list);
  const el = fixture.nativeElement as HTMLElement;
  return { fixture, http, router, el, panel: () => el.querySelector('.detail-body')!.textContent!.trim() };
}

describe('If the API contract changed', () => {
  it('detail endpoint moved (404 at /api/quotes/{id}): the list works, but every quote claims to be "no longer available"', async () => {
    const { fixture, http, el, panel } = await openApp('/quotes/1', [{ id: 1, author: 'A', text: 'T' }]);
    http.expectOne('/api/quotes/1').flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(el.querySelectorAll('li.card').length).toBe(1);
    expect(panel()).toContain('no longer available');
  });

  it('`id` renamed, opened by URL: the quote still loads (the id comes from the URL) but its number is blank', async () => {
    const { fixture, http, el } = await openApp('/quotes/2', []);
    http.expectOne('/api/quotes/2').flush({ quoteId: 2, author: 'A', text: 'Still shown' });
    await fixture.whenStable();
    expect(el.querySelector('.detail-body blockquote')!.textContent).toBe('Still shown');
    expect(el.querySelector('.detail-body .id')!.textContent).toBe('Quote #');
  });

  it('`id` renamed, in the list: quotes are listed, but every card links to /quotes/undefined, which is rejected without a request', async () => {
    const { fixture, http, router, el, panel } = await openApp('/quotes', [{ quoteId: 1, author: 'A', text: 'T' }]);
    await fixture.whenStable();
    const link = el.querySelector<HTMLAnchorElement>('li.card a')!;
    expect(link.getAttribute('href')).toBe('/quotes/undefined');
    link.click();
    await fixture.whenStable();
    expect(router.url).toBe('/quotes/undefined');
    expect(panel()).toContain('not a valid quote link');
    http.expectNone((r) => r.url.startsWith('/api/quotes/'));
  });

  it('`id` became a GUID: cards link to it, the parameter is rejected, and no detail request is sent', async () => {
    const guid = '0b9f3c1e-0000-4000-8000-000000000001';
    const { fixture, http, router, el, panel } = await openApp('/quotes', [{ id: guid, author: 'A', text: 'T' }]);
    await fixture.whenStable();
    expect(el.querySelector('li.card a')!.getAttribute('href')).toBe(`/quotes/${guid}`);
    await router.navigateByUrl(`/quotes/${guid}`);
    await fixture.whenStable();
    expect(panel()).toContain('not a valid quote link');
    http.expectNone((r) => r.url.startsWith('/api/quotes/'));
  });
});

describe('If the list contract, GET /api/quotes, changed', () => {
  /** Opens the list with a changed answer and reports what the user gets, plus the errors Angular would log. */
  async function openList(body: object | null, status = 200) {
    installDialogShim();
    const errors: string[] = [];
    TestBed.configureTestingModule({
      rethrowApplicationErrors: false, // as in production: a rendering error is reported, not thrown at the test
      providers: [
        provideApiHttp(),
        provideHttpClientTesting(),
        provideRouter(routes, withComponentInputBinding()),
        { provide: ErrorHandler, useValue: { handleError: (e: Error) => errors.push(e.message) } },
      ],
    });
    const fixture = TestBed.createComponent(App);
    await TestBed.inject(Router).navigateByUrl('/quotes');
    await fixture.whenStable();
    TestBed.inject(HttpTestingController)
      .expectOne('/api/quotes?page=1&size=10')
      .flush(body, { status, statusText: status === 200 ? 'OK' : 'Not Found' });
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    const summary = () => el.querySelector('.list-col .summary')!.textContent!.replace(/\s+/g, ' ').trim();
    const search = async (term: string) => {
      const input = el.querySelector<HTMLInputElement>('#quote-search')!;
      input.value = term;
      input.dispatchEvent(new Event('input'));
      await fixture.whenStable();
    };
    return { el, errors, summary, search, cards: () => el.querySelectorAll('li.card').length };
  }

  it('array wrapped as { items, total }: no quotes, no error message, a rendering error and a broken title', async () => {
    const { el, errors, summary, cards } = await openList({ items: [{ id: 1, author: 'A', text: 'T' }], total: 1 });
    expect(cards()).toBe(0);
    expect(summary()).toBe('quotes on this page · Page 1'); // the count is missing
    expect(document.title).toBe('undefined quotes · Page 1 · Quotes Explorer');
    expect(el.querySelector('.list-col [role="alert"]')).toBeNull(); // the user is not told
    expect(errors.length).toBeGreaterThan(0);
  });

  it('null instead of an array: the loading skeleton never goes away', async () => {
    const { el, errors, summary } = await openList(null);
    expect(summary()).toBe('Loading quotes… · Page 1');
    expect(el.querySelector('.list-col [aria-busy="true"]')).not.toBeNull();
    expect(errors.length).toBeGreaterThan(0);
  });

  it('list endpoint moved (404): reported as an error with Retry', async () => {
    const { el, errors } = await openList(null, 404);
    expect(el.querySelector('.list-col [role="alert"]')!.textContent).toContain('responded with an error (HTTP 404)');
    expect(errors).toEqual([]);
  });

  it('`author` renamed: rendering the card fails, and so does the first search', async () => {
    const { errors, search } = await openList([{ id: 1, writer: 'A', text: 'T' }]);
    expect(errors[0]).toContain("reading 'trim'"); // initials()
    errors.length = 0;
    await search('a');
    expect(errors[0]).toContain("reading 'toLowerCase'"); // filteredQuotes
  });
});
