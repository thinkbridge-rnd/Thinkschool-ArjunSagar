import { Location } from '@angular/common';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Type } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { NavigationEnd, NavigationError, Router, Routes, provideRouter, withComponentInputBinding } from '@angular/router';
import axe from 'axe-core';
import { App } from './app';
import { routes } from './app.routes';
import { AuthService } from './auth/auth.service';
import { provideApiHttp } from './http/provide-api-http';
import { Quote } from './quotes/quote.model';
import { installDialogShim } from './shared/dialog-shim';
import { signInForTest } from './shared/sign-in-for-test';

const LIST = '/api/quotes?page=1&size=10';
const makeQuotes = (count: number, start = 1): Quote[] =>
  Array.from({ length: count }, (_, i) => ({ id: start + i, author: `Author ${start + i}`, text: `List text ${start + i}` }));

/** The app's routes with the detail's dynamic import replaced, so a test decides when (or whether) the chunk arrives. */
function withDetailLoader(load: () => Promise<Type<unknown>>): Routes {
  return routes.map((r) => (r.path === 'quotes' ? { ...r, children: r.children!.map((c) => (c.loadComponent ? { ...c, loadComponent: load } : c)) } : r));
}
const realDetail = () => import('./quotes/quote-detail').then((m) => m.QuoteDetail as Type<unknown>);

/** The whole app, started at `url` like a page load. */
async function start(url: string, options: { signedIn?: boolean; routes?: Routes } = {}) {
  installDialogShim();
  TestBed.configureTestingModule({
    providers: [
      provideApiHttp(),
      provideHttpClientTesting(),
      provideRouter(options.routes ?? routes, withComponentInputBinding()),
    ],
  });
  const http = TestBed.inject(HttpTestingController);
  const router = TestBed.inject(Router);
  const location = TestBed.inject(Location);
  const auth = TestBed.inject(AuthService);
  if (options.signedIn) signInForTest();
  location.go(url);
  const fixture = TestBed.createComponent(App);
  router.initialNavigation();
  const el = fixture.nativeElement as HTMLElement;

  const settle = async () => {
    for (let i = 0; i < 4; i++) {
      await new Promise((r) => setTimeout(r));
      // A navigation waiting for its chunk keeps the app unstable on purpose in some tests: do not wait for ever.
      await Promise.race([fixture.whenStable(), new Promise((r) => setTimeout(r, 20))]);
    }
  };
  /** Every request sent since the last call that is not the list's. */
  const detailRequests = (): TestRequest[] => http.match((r) => r.url !== '/api/quotes' && r.method === 'GET');
  const answerList = async (quotes: Quote[] = makeQuotes(10)) => {
    http.expectOne(LIST).flush(quotes);
    await settle();
  };
  const go = async (to: string) => {
    void router.navigateByUrl(to);
    await settle();
  };
  const back = async () => {
    location.back();
    await settle();
  };
  const card = (id: number) => el.querySelector<HTMLAnchorElement>(`a[data-quote-id="${id}"]`)!;
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === label) as HTMLButtonElement;
  const type = async (selector: string, value: string) => {
    const input = el.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await settle();
  };
  /** Fills in and submits the /sign-in page's form, then answers the login. */
  const signInOnPage = async () => {
    await type('#page-signin-email', 'reader@example.test');
    await type('#page-signin-password', 'pw');
    el.querySelector('app-sign-in-page form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    http.expectOne('/api/auth/login').flush({ access_token: 't', refresh_token: 'r', expires_in: 900 });
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await settle();
  };
  const panel = () => el.querySelector('app-quote-detail');
  await settle();
  return { fixture, http, router, location, auth, el, settle, detailRequests, answerList, go, back, card, button, type, signInOnPage, panel };
}

afterEach(() => vi.useRealTimers());

describe('Routes', () => {
  it.each(['/', '', '/quotes', '/quotes/', '/quotes//', '/quotes/?x=1'])('%j shows the list and requests only the list', async (url) => {
    const { http, router, el, detailRequests } = await start(url, { signedIn: true });
    expect(router.url).toMatch(/^\/quotes(\?x=1)?$/);
    expect(el.querySelector('app-quote-explorer')).not.toBeNull();
    http.expectOne(LIST);
    expect(detailRequests()).toEqual([]); // in particular not GET /api/quotes/, which would answer with an array
    http.verify();
  });

  it.each([true, false])('navigating inside the app to /quotes/ is the list too (signed in: %s)', async (signedIn) => {
    const { answerList, go, detailRequests, panel, router, http } = await start('/quotes', { signedIn });
    await answerList();
    await go('/quotes/');
    expect(router.url).toBe('/quotes');
    expect(panel()).toBeNull();
    expect(detailRequests()).toEqual([]);
    http.verify();
  });

  it.each(['/nope', '/quotes/5/edit', '/api/quotes/5'])('%s is "Page not found", without the quotes heading or any request', async (url) => {
    const { http, el } = await start(url, { signedIn: true });
    expect(el.textContent).toContain('Page not found');
    expect(el.querySelector('app-quote-explorer')).toBeNull();
    expect(el.querySelector('.add-button')).toBeNull();
    http.verify();
  });
});

describe('authGuard', () => {
  it('signed out: a click on View details redirects to /sign-in, and neither the chunk nor the quote is requested', async () => {
    const load = vi.fn(realDetail);
    const { answerList, card, settle, router, el, detailRequests, http } = await start('/quotes', { routes: withDetailLoader(load) });
    await answerList();
    card(3).click();
    await settle();
    expect(router.url).toBe('/sign-in?returnUrl=%2Fquotes%2F3');
    expect(el.querySelector('app-sign-in-page')).not.toBeNull();
    expect(document.activeElement?.id).toBe('page-signin-email');
    expect(document.title).toBe('Sign in · Quotes Explorer');
    expect(load).not.toHaveBeenCalled();
    expect(detailRequests()).toEqual([]);
    http.verify();
  });

  it('signed out: a direct URL redirects too; signing in then opens that quote', async () => {
    const { router, http, signInOnPage, detailRequests, settle, panel } = await start('/quotes/7');
    expect(router.url).toBe('/sign-in?returnUrl=%2Fquotes%2F7');
    http.verify();

    await signInOnPage();
    expect(router.url).toBe('/quotes/7');
    http.expectOne(LIST).flush(makeQuotes(10));
    const [req, ...others] = detailRequests();
    expect(others).toEqual([]);
    expect(req.request.url).toBe('/api/quotes/7');
    req.flush({ id: 7, author: 'A', text: 'Detail seven' });
    await settle();
    expect(panel()!.textContent).toContain('Detail seven');
    expect(document.activeElement?.id).toBe('quote-detail-title');
  });

  it('signed in: the quote opens', async () => {
    const { answerList, card, settle, router, detailRequests, panel } = await start('/quotes', { signedIn: true });
    await answerList();
    card(3).click();
    await settle();
    expect(router.url).toBe('/quotes/3');
    detailRequests()[0].flush({ id: 3, author: 'A', text: 'Detail three' });
    await settle();
    expect(panel()!.textContent).toContain('Detail three');
  });

  it('signing in through the header dialog while on /sign-in continues to the quote as well', async () => {
    const { router, settle } = await start('/quotes/7');
    signInForTest();
    await settle();
    expect(router.url).toBe('/quotes/7');
  });

  it('Back after signing in returns to the list, not to /sign-in; page and search survive the detour', async () => {
    const { answerList, http, button, card, settle, type, signInOnPage, router, back, el } = await start('/quotes');
    await answerList();
    button('Next').click();
    await settle();
    http.expectOne('/api/quotes?page=2&size=10').flush(makeQuotes(10, 11));
    await type('#quote-search', 'author 15');
    card(15).click();
    await settle();
    await signInOnPage();

    http.expectOne('/api/quotes?page=2&size=10').flush(makeQuotes(10, 11));
    await settle();
    expect(router.url).toBe('/quotes/15');
    expect(el.querySelector<HTMLInputElement>('#quote-search')!.value).toBe('author 15');
    expect(el.querySelectorAll('li.card').length).toBe(1);

    await back();
    expect(router.url).toBe('/quotes');
  });

  it('a hostile returnUrl ends at /quotes', async () => {
    const { signInOnPage, router } = await start('/sign-in?returnUrl=%2F%2Fevil.example%2Fquotes%2F5');
    await signInOnPage();
    expect(router.url).toBe('/quotes');
  });

  it('/sign-in while signed in continues to the destination without showing the form', async () => {
    const { router, el } = await start('/sign-in?returnUrl=%2Fquotes%2F5', { signedIn: true });
    expect(router.url).toBe('/quotes/5');
    expect(el.querySelector('app-sign-in-page')).toBeNull();
  });
});

describe('Route parameter', () => {
  it.each(['0', '-1', 'abc', '1.5', '1e0', '01', '+1', '%201', '2147483648', '%2F', '..%2F5', '5%2F6'])(
    '/quotes/%s explains the link is invalid and sends no detail request',
    async (raw) => {
      const { answerList, detailRequests, panel, http, el } = await start(`/quotes/${raw}`, { signedIn: true });
      await answerList();
      expect(panel()!.textContent).toContain('This is not a valid quote link');
      expect(panel()!.querySelector('[role="status"]')!.textContent).toBe('This is not a valid quote link');
      expect(el.querySelector('li.card.selected')).toBeNull();
      expect(detailRequests()).toEqual([]);
      http.verify();
    },
  );

  it('the path parameter wins over a query parameter of the same name', async () => {
    const { detailRequests } = await start('/quotes/5?id=9', { signedIn: true });
    expect(detailRequests().map((r) => r.request.url)).toEqual(['/api/quotes/5']);
  });

  it('an API 404 (nonexistent or soft-deleted; the API does not say which) shows "no longer available"', async () => {
    const { detailRequests, settle, panel } = await start('/quotes/999', { signedIn: true });
    detailRequests()[0].flush({ title: 'Not Found', status: 404 }, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(panel()!.textContent).toContain('This quote is no longer available');
  });

  it('switching quotes reuses the component, cancels the superseded request and shows only the last quote', async () => {
    const { answerList, go, detailRequests, panel, settle } = await start('/quotes/1', { signedIn: true });
    await answerList();
    const first = detailRequests()[0];
    const element = panel();
    await go('/quotes/2');
    const second = detailRequests()[0];
    await go('/quotes/3');
    expect(first.cancelled).toBe(true);
    expect(second.cancelled).toBe(true);
    detailRequests()[0].flush({ id: 3, author: 'A', text: 'Detail three' });
    await settle();
    expect(panel()).toBe(element);
    expect(panel()!.textContent).toContain('Detail three');
  });

  it('valid → invalid cancels the request', async () => {
    const { go, detailRequests, panel } = await start('/quotes/1', { signedIn: true });
    const req = detailRequests()[0];
    await go('/quotes/abc');
    expect(req.cancelled).toBe(true);
    expect(detailRequests()).toEqual([]);
    expect(panel()!.textContent).toContain('not a valid quote link');
  });

  it('valid → invalid cancels a pending retry timer', async () => {
    const { go, detailRequests } = await start('/quotes/1', { signedIn: true });
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] }); // rxjs retry timers only
    detailRequests()[0].flush('x', { status: 503, statusText: 'Unavailable' });
    await go('/quotes/abc');
    await vi.advanceTimersByTimeAsync(10_000);
    expect(detailRequests()).toEqual([]);
  });
});

describe('Back and Forward', () => {
  it('move between the list and quotes; focus goes to the panel, then back to the card', async () => {
    const { answerList, card, settle, back, location, router, detailRequests, panel, http } = await start('/quotes', { signedIn: true });
    await answerList();
    card(3).focus();
    card(3).click();
    await settle();
    detailRequests()[0].flush({ id: 3, author: 'A', text: 'x' });
    await settle();

    await back();
    expect(router.url).toBe('/quotes');
    expect(panel()).toBeNull();
    expect(document.activeElement).toBe(card(3));
    http.expectNone(LIST); // the list was never destroyed

    location.forward();
    await settle();
    expect(router.url).toBe('/quotes/3');
    expect(detailRequests().length).toBe(1);
    expect(document.activeElement?.id).toBe('quote-detail-title');
  });

  it('Forward to a quote after signing out is guarded', async () => {
    const { answerList, go, back, location, auth, settle, router, detailRequests } = await start('/quotes', { signedIn: true });
    await answerList();
    await go('/quotes/3');
    await back();
    detailRequests();
    auth.signOut();
    await settle();
    location.forward();
    await settle();
    expect(router.url).toBe('/sign-in?returnUrl=%2Fquotes%2F3');
    expect(detailRequests()).toEqual([]);
  });
});

describe('The session ends', () => {
  it('while a quote is open: the panel is gone in the next render, the URL is /quotes, Forward/Back stay guarded', async () => {
    const { answerList, card, settle, detailRequests, panel, button, router, fixture, el } = await start('/quotes', { signedIn: true });
    await answerList();
    card(3).click();
    await settle();
    detailRequests()[0].flush({ id: 3, author: 'A', text: 'Protected text' });
    await settle();

    button('Sign out').click();
    fixture.detectChanges(); // one render, before any navigation can have finished
    expect(panel()).toBeNull();
    expect(el.textContent).not.toContain('Protected text');

    await settle();
    expect(router.url).toBe('/quotes');
    expect(document.activeElement?.textContent?.trim()).toBe('Sign in'); // focus is not pulled back into the list
  });

  it('while the detail request is pending: it is cancelled', async () => {
    const { detailRequests, auth, settle, router } = await start('/quotes/3', { signedIn: true });
    const req = detailRequests()[0];
    auth.signOut();
    await settle();
    expect(req.cancelled).toBe(true);
    expect(router.url).toBe('/quotes');
  });

  it('while a retry timer is pending: nothing more is sent', async () => {
    const { detailRequests, auth, settle } = await start('/quotes/3', { signedIn: true });
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    detailRequests()[0].flush('x', { status: 503, statusText: 'Unavailable' });
    auth.signOut();
    await settle();
    await vi.advanceTimersByTimeAsync(10_000);
    expect(detailRequests()).toEqual([]);
  });

  it.each([
    ['from the list', '/quotes', '/quotes'],
    ['from another page', '/nope', '/nope'],
  ])('while the detail chunk is still loading (%s): the late chunk opens nothing', async (_name, from, expected) => {
    let arrive!: () => void;
    const chunk = new Promise<Type<unknown>>((resolve) => (arrive = () => void realDetail().then(resolve)));
    const { go, auth, settle, router, panel, detailRequests } = await start(from, {
      signedIn: true,
      routes: withDetailLoader(() => chunk),
    });
    const ended: string[] = [];
    router.events.subscribe((e) => e instanceof NavigationEnd && ended.push(e.url));

    await go('/quotes/3');
    expect(router.currentNavigation()).not.toBeNull(); // the guard passed; waiting for the chunk
    auth.signOut();
    await settle();
    arrive();
    await settle();

    expect(router.url).toBe(expected);
    expect(ended).toEqual([]);
    expect(panel()).toBeNull();
    expect(detailRequests()).toEqual([]);
  });

  it('while switching from an open quote to one whose navigation is pending: ends at the list', async () => {
    const { go, auth, settle, router, panel, detailRequests } = await start('/quotes/3', { signedIn: true });
    detailRequests();
    void router.navigateByUrl('/quotes/4'); // not awaited: sign-out happens in the same task
    auth.signOut();
    await settle();
    expect(panel()).toBeNull();
    expect(router.url).toMatch(/^\/(quotes|sign-in\?returnUrl=%2Fquotes%2F4)$/);
    await go('/quotes');
    expect(detailRequests()).toEqual([]);
  });

  it('after a sign-in whose chunk is still loading: stays on /sign-in, which can be used again', async () => {
    let arrive!: () => void;
    const chunk = new Promise<Type<unknown>>((resolve) => (arrive = () => void realDetail().then(resolve)));
    const { signInOnPage, auth, settle, router } = await start('/quotes/7', { routes: withDetailLoader(() => chunk) });
    await signInOnPage();
    auth.signOut();
    await settle();
    arrive();
    await settle();
    expect(router.url).toBe('/sign-in?returnUrl=%2Fquotes%2F7');
    await signInOnPage();
    expect(router.url).toBe('/quotes/7');
  });

  /** Opens quote 3, then submits a new quote with the dialog and returns its pending POST. */
  async function submitDraftWithQuoteOpen() {
    const ctx = await start('/quotes/3', { signedIn: true });
    await ctx.answerList();
    ctx.detailRequests()[0].flush({ id: 3, author: 'A', text: 'Protected text' });
    await ctx.settle();
    ctx.button('Add quote').click();
    await ctx.type('#quote-author', 'Draft author');
    await ctx.type('#quote-text', 'Draft text');
    ctx.el.querySelector('.quote-form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await ctx.settle();
    const post = ctx.http.expectOne((r) => r.method === 'POST' && r.url === '/api/quotes');
    const draft = () => [
      ctx.el.querySelector<HTMLInputElement>('#quote-author')!.value,
      ctx.el.querySelector<HTMLTextAreaElement>('#quote-text')!.value,
    ];
    const dialog = ctx.el.querySelector<HTMLDialogElement>('dialog.modal:not(.small)')!;
    return { ...ctx, post, draft, dialog };
  }

  it('by a 401 for the current session: the quote closes; the dialog, its draft and its focus stay', async () => {
    const { post, draft, dialog, settle, panel, router, el } = await submitDraftWithQuoteOpen();
    post.flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    expect(panel()).toBeNull();
    expect(el.textContent).not.toContain('Protected text');
    expect(router.url).toBe('/quotes');
    expect(dialog.open).toBe(true);
    expect(draft()).toEqual(['Draft author', 'Draft text']);
    expect(document.activeElement?.id).toBe('signin-email');
  });

  it('a stale 401 from an earlier session does not close the quote the new session opened', async () => {
    const { post, draft, auth, go, settle, panel, router, detailRequests } = await submitDraftWithQuoteOpen();
    auth.signOut();
    await settle();
    signInForTest('second@example.test');
    await go('/quotes/4');
    detailRequests()[0].flush({ id: 4, author: 'A', text: 'Second session text' });
    post.flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    expect(auth.isSignedIn()).toBe(true);
    expect(router.url).toBe('/quotes/4');
    expect(panel()!.textContent).toContain('Second session text');
    expect(draft()).toEqual(['Draft author', 'Draft text']);
  });

  it('an unsaved draft survives being sent to /sign-in and back', async () => {
    const { answerList, button, type, el, card, settle, signInOnPage } = await start('/quotes');
    await answerList();
    button('Add quote').click();
    await type('#quote-text', 'Half written');
    el.querySelector<HTMLButtonElement>('button[aria-label="Close add quote panel"]')!.click();
    card(3).click();
    await settle();
    await signInOnPage();
    expect(el.querySelector<HTMLTextAreaElement>('#quote-text')!.value).toBe('Half written');
  });
});

describe('Changing page while a navigation away from the list is pending (review finding R1)', () => {
  const page2 = '/api/quotes?page=2&size=10';
  const firstCard = (el: HTMLElement) => el.querySelector<HTMLAnchorElement>('li.card a')!.dataset['quoteId'];

  function heldChunk() {
    let arrive!: () => void;
    const chunk = new Promise<Type<unknown>>((resolve) => (arrive = () => void realDetail().then(resolve)));
    return { load: () => chunk, arrive: () => arrive() };
  }

  it('Next: the page wins; the late detail chunk opens nothing and requests nothing', async () => {
    const { load, arrive } = heldChunk();
    const { http, answerList, card, button, settle, router, el, panel, detailRequests } = await start('/quotes', {
      signedIn: true,
      routes: withDetailLoader(load),
    });
    await answerList();
    card(3).click();
    await settle();
    expect(router.currentNavigation()?.extractedUrl.toString()).toBe('/quotes/3'); // pending: waiting for the chunk

    button('Next').click();
    http.expectOne(page2).flush(makeQuotes(10, 11));
    await settle();
    arrive();
    await settle();

    expect(router.url).toBe('/quotes');
    expect(router.currentNavigation()).toBeNull();
    expect(firstCard(el)).toBe('11');
    expect(panel()).toBeNull();
    expect(detailRequests()).toEqual([]);

    card(12).click(); // and quotes can still be opened afterwards
    await settle();
    expect(router.url).toBe('/quotes/12');
    expect(detailRequests().map((r) => r.request.url)).toEqual(['/api/quotes/12']);
  });

  it('Previous: the same', async () => {
    const { load, arrive } = heldChunk();
    const { http, answerList, card, button, settle, router, el, panel, detailRequests } = await start('/quotes', {
      signedIn: true,
      routes: withDetailLoader(load),
    });
    await answerList();
    button('Next').click();
    http.expectOne(page2).flush(makeQuotes(10, 11));
    await settle();
    card(12).click();
    await settle();
    expect(router.currentNavigation()?.extractedUrl.toString()).toBe('/quotes/12');

    button('Previous').click();
    await answerList();
    arrive();
    await settle();

    expect(router.url).toBe('/quotes');
    expect(firstCard(el)).toBe('1');
    expect(panel()).toBeNull();
    expect(detailRequests()).toEqual([]);
  });

  it('signed out, while the sign-in chunk is loading: the page wins too', async () => {
    let arrive!: () => void;
    const chunk = new Promise<Type<unknown>>(
      (resolve) => (arrive = () => void import('./auth/sign-in-page').then((m) => resolve(m.SignInPage))),
    );
    const { http, answerList, card, button, settle, router, el } = await start('/quotes', {
      routes: routes.map((r) => (r.path === 'sign-in' ? { ...r, loadComponent: () => chunk } : r)),
    });
    await answerList();
    card(3).click();
    await settle();
    expect(router.currentNavigation()).not.toBeNull();

    button('Next').click();
    http.expectOne(page2).flush(makeQuotes(10, 11));
    await settle();
    arrive();
    await settle();

    expect(router.url).toBe('/quotes');
    expect(firstCard(el)).toBe('11');
  });
});

describe('Page changes the store ignores leave the open or opening quote alone', () => {
  /** Refresh makes the list pending; Next, clicked before the button is rendered disabled, reaches the store and is ignored. */
  const refreshThenNext = (button: (label: string) => HTMLButtonElement) => {
    button('Refresh').click();
    expect(button('Next').disabled).toBe(false); // so this really is the store's decision, not the browser's
    button('Next').click();
  };

  it('a quote that is still being opened opens after an ignored Next', async () => {
    let arrive!: () => void;
    const chunk = new Promise<Type<unknown>>((resolve) => (arrive = () => void realDetail().then(resolve)));
    const { answerList, card, button, settle, router, detailRequests, http } = await start('/quotes', {
      signedIn: true,
      routes: withDetailLoader(() => chunk),
    });
    await answerList();
    card(3).click();
    await settle();
    expect(router.currentNavigation()?.extractedUrl.toString()).toBe('/quotes/3');

    refreshThenNext(button);
    await settle();
    http.expectNone('/api/quotes?page=2&size=10');
    expect(router.currentNavigation()).not.toBeNull();
    await answerList();
    arrive();
    await settle();
    expect(router.url).toBe('/quotes/3');
    expect(detailRequests().map((r) => r.request.url)).toEqual(['/api/quotes/3']);
  });

  it('an open quote stays open after an ignored Next, and closes on an accepted one', async () => {
    const { answerList, button, settle, router, panel, http } = await start('/quotes/3', { signedIn: true });
    await answerList();
    refreshThenNext(button);
    await settle();
    expect(router.url).toBe('/quotes/3');
    expect(panel()).not.toBeNull();
    http.expectNone('/api/quotes?page=2&size=10');
    await answerList();

    button('Next').click();
    http.expectOne('/api/quotes?page=2&size=10').flush(makeQuotes(1, 11));
    await settle();
    expect(router.url).toBe('/quotes');
    expect(panel()).toBeNull();
  });

  it('Previous: the same, for a quote being opened and for an open one', async () => {
    let arrive!: () => void;
    const chunk = new Promise<Type<unknown>>((resolve) => (arrive = () => void realDetail().then(resolve)));
    const { answerList, card, button, settle, router, panel, http } = await start('/quotes', {
      signedIn: true,
      routes: withDetailLoader(() => chunk),
    });
    const answerPage2 = async () => {
      http.expectOne('/api/quotes?page=2&size=10').flush(makeQuotes(10, 11));
      await settle();
    };
    const refreshThenPrevious = async () => {
      button('Refresh').click();
      expect(button('Previous').disabled).toBe(false);
      button('Previous').click();
      await settle();
      http.expectNone(LIST);
    };
    await answerList();
    button('Next').click();
    await answerPage2();
    card(12).click();
    await settle();

    await refreshThenPrevious();
    expect(router.currentNavigation()?.extractedUrl.toString()).toBe('/quotes/12'); // still being opened
    await answerPage2();
    arrive();
    await settle();
    expect(router.url).toBe('/quotes/12');

    await refreshThenPrevious();
    expect(router.url).toBe('/quotes/12');
    expect(panel()).not.toBeNull();

    await answerPage2();
    button('Previous').click(); // accepted
    await answerList();
    expect(router.url).toBe('/quotes');
    expect(panel()).toBeNull();
  });
});

describe('Creating quotes while the list is loading', () => {
  async function startSignedIn() {
    const ctx = await start('/quotes', { signedIn: true });
    const submit = async (n: number) => {
      await ctx.type('#quote-author', `New ${n}`);
      await ctx.type('#quote-text', `Created ${n}`);
      ctx.el.querySelector('.quote-form')!.dispatchEvent(new Event('submit', { cancelable: true }));
      await ctx.settle();
      return ctx.http.expectOne((r) => r.method === 'POST' && r.url === '/api/quotes');
    };
    const created = async (post: TestRequest, id: number) => {
      post.flush({ id, author: 'New', text: 'Created' }, { status: 201, statusText: 'Created' });
      await ctx.settle();
    };
    const listed = () => Array.from(ctx.el.querySelectorAll<HTMLElement>('li.card a')).map((a) => Number(a.dataset['quoteId']));
    return { ...ctx, submit, created, listed };
  }

  it('a creation supersedes the pending list request; the list shows what the newer request returns', async () => {
    const { http, button, submit, created, listed, settle } = await startSignedIn();
    const beforeCreation = http.expectOne(LIST);
    button('Add quote').click();
    await created(await submit(1), 3);
    expect(beforeCreation.cancelled).toBe(true);
    expect(listed()).toEqual([]); // the created quote is not inserted; the list waits for the server

    http.expectOne(LIST).flush(makeQuotes(3));
    await settle();
    expect(listed()).toEqual([1, 2, 3]);
  });

  it('two creations close together: the first reload is superseded by the second, which shows both', async () => {
    const { http, answerList, button, submit, created, listed, settle, el } = await startSignedIn();
    await answerList(makeQuotes(2));
    button('Add quote').click();
    await created(await submit(1), 3);
    const firstReload = http.expectOne(LIST);
    await created(await submit(2), 4);
    expect(firstReload.cancelled).toBe(true);
    expect(el.querySelector('.list-col [aria-busy="true"]')).not.toBeNull();

    http.expectOne(LIST).flush(makeQuotes(4));
    await settle();
    expect(listed()).toEqual([1, 2, 3, 4]);
    expect(el.querySelector('.list-col [aria-busy="true"]')).toBeNull();
  });

  it('a creation while the list waits to retry: one new request, and the old retry never fires', async () => {
    const { http, button, submit, created, listed, settle } = await startSignedIn();
    button('Add quote').click();
    const post = await submit(1);
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    http.expectOne(LIST).flush('x', { status: 503, statusText: 'Unavailable' });
    await created(post, 3);
    http.expectOne(LIST).flush(makeQuotes(3));
    await vi.advanceTimersByTimeAsync(10_000);
    http.expectNone(LIST);
    await settle();
    expect(listed()).toEqual([1, 2, 3]);
  });

  it('a creation from a full page 1 does not put the quote there: the API orders by id, so it is on page 2', async () => {
    const { http, answerList, button, submit, created, listed, settle, el } = await startSignedIn();
    await answerList(makeQuotes(10));
    button('Add quote').click();
    await created(await submit(1), 11);
    await answerList(makeQuotes(10));
    expect(listed()).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
    el.querySelector<HTMLButtonElement>('button[aria-label="Close add quote panel"]')!.click();
    button('Next').click();
    http.expectOne('/api/quotes?page=2&size=10').flush(makeQuotes(1, 11));
    await settle();
    expect(listed()).toEqual([11]);
  });

  it('a quote whose creation finishes on another page requests no list there', async () => {
    const { http, answerList, button, submit, created, go, router } = await startSignedIn();
    await answerList(makeQuotes(2));
    button('Add quote').click();
    const post = await submit(1);
    await go('/nope');
    expect(router.url).toBe('/nope');
    await created(post, 3);
    http.expectNone(LIST);
    await go('/quotes');
    http.expectOne(LIST); // coming back loads fresh data
  });
});

describe('A lazy chunk that cannot be downloaded', () => {
  it('is reported, and Try again opens the quote once it can be', async () => {
    const load = vi.fn(realDetail).mockRejectedValueOnce(new TypeError('Failed to fetch dynamically imported module'));
    const { answerList, router, settle, el, button, panel } = await start('/quotes', { signedIn: true, routes: withDetailLoader(load) });
    await answerList();
    const errors: unknown[] = [];
    router.events.subscribe((e) => e instanceof NavigationError && errors.push(e.error));
    router.navigateByUrl('/quotes/3').catch(() => undefined);
    await settle();
    expect(errors.length).toBe(1);
    expect(router.url).toBe('/quotes');
    expect(el.querySelector('main [role="alert"]')!.textContent).toContain('This page could not be opened');

    button('Try again').click();
    await settle();
    expect(panel()).not.toBeNull();
    expect(el.querySelector('main > [role="alert"]')).toBeNull();
  });
});

describe('Accessibility of the new pages', () => {
  it.each([
    ['/sign-in', false],
    ['/nope', false],
    ['/quotes/abc', true],
  ])('%s has no axe violations and no duplicate ids', async (url, signedIn) => {
    const { el, http } = await start(url, { signedIn });
    http.match(LIST).forEach((r) => r.flush(makeQuotes(3)));
    const result = await axe.run(el, { rules: { 'color-contrast': { enabled: false } } });
    expect(result.violations.map((v) => v.id)).toEqual([]);
    const ids = Array.from(el.querySelectorAll('[id]')).map((n) => n.id);
    expect(ids.length).toBe(new Set(ids).size);
  });
});
