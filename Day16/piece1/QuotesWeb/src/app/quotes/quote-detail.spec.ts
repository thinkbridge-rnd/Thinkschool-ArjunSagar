import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Quote } from './quote.model';
import { QuoteDetail } from './quote-detail';
import { provideApiHttp } from '../http/provide-api-http';

const detailUrl = (id: number) => `/api/quotes/${id}`;
const quote = (id: number, text = `Detail text ${id}`): Quote => ({ id, author: `Author ${id}`, text });

function setup(id = 7) {
  TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(QuoteDetail);
  fixture.componentRef.setInput('id', String(id));
  const http = TestBed.inject(HttpTestingController);
  const el = fixture.nativeElement as HTMLElement;
  const cmp = fixture.componentInstance;
  const text = () => el.textContent ?? '';
  const status = () => el.querySelector('[role="status"]')?.textContent?.trim();
  const settle = () => fixture.whenStable();
  const setId = async (next: number) => {
    fixture.componentRef.setInput('id', String(next));
    await fixture.whenStable();
  };
  const retry = async () => {
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === 'Retry')!.click();
    await fixture.whenStable();
  };
  return { fixture, http, el, cmp, text, status, settle, setId, retry };
}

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

describe('QuoteDetail — states', () => {
  it('requests GET /api/quotes/{id}, announces loading, then shows the fetched quote', async () => {
    const { http, el, text, status, settle } = setup(7);
    await settle();
    const req = http.expectOne(detailUrl(7));
    expect(req.request.method).toBe('GET');
    expect(el.querySelector('section')!.getAttribute('aria-busy')).toBe('true');
    expect(status()).toBe('Loading quote 7');

    req.flush(quote(7));
    await settle();
    expect(el.querySelector('section')!.getAttribute('aria-busy')).toBe('false');
    expect(text()).toContain('Detail text 7');
    expect(text()).toContain('Author 7');
    expect(text()).toContain('#7');
    expect(status()).toBe('Quote 7 loaded');
    // The region has an accessible name: it is labelled by its heading.
    const labelledBy = el.querySelector('section')!.getAttribute('aria-labelledby')!;
    expect(el.querySelector(`#${labelledBy}`)!.textContent).toBe('Quote details');
  });

  it('shows "no longer available" for a 404, announces it politely and offers no Retry', async () => {
    const { http, el, text, status, settle } = setup(7);
    await settle();
    http.expectOne(detailUrl(7)).flush('', { status: 404, statusText: 'Not Found' });
    await settle();
    expect(text()).toContain('This quote is no longer available');
    expect(status()).toBe('Quote 7 is no longer available');
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.trim() === 'Retry')).toBe(false);
  });

  it('shows an alert for a server error, and Retry repeats the same request and recovers', async () => {
    const { http, el, text, settle, retry } = setup(7);
    await settle();
    http.expectOne(detailUrl(7)).flush('boom', { status: 500, statusText: 'Server Error' });
    await settle();
    expect(el.querySelector('[role="alert"]')).not.toBeNull();
    expect(text()).toContain('HTTP 500');

    await retry();
    http.expectOne(detailUrl(7)).flush(quote(7));
    await settle();
    expect(el.querySelector('[role="alert"]')).toBeNull();
    expect(text()).toContain('Detail text 7');
  });

  it('reports an unreachable API (network error) and recovers through Retry', async () => {
    const { http, text, settle, retry } = setup(7);
    await settle();
    // GETs are retried twice on a network error (after 500 ms, then 1000 ms) before the error is shown.
    await failEveryAttempt(() => http.expectOne(detailUrl(7)).error(new ProgressEvent('error')), () => {
      http.expectNone(detailUrl(7));
      expect(text()).not.toContain('could not be reached');
    });
    await settle();
    expect(text()).toContain('could not be reached');
    await retry();
    http.expectOne(detailUrl(7)).flush(quote(7));
    await settle();
    expect(text()).toContain('Detail text 7');
  });
});

describe('QuoteDetail — retries and cancellation', () => {
  afterEach(() => vi.useRealTimers());

  it('a new id while a retry is pending cancels the old retry timer; only the new quote is requested', async () => {
    const { http, text, settle, setId } = setup(7);
    await settle();
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    http.expectOne(detailUrl(7)).flush('x', { status: 503, statusText: 'Unavailable' });
    await setId(8);
    http.expectOne(detailUrl(8)).flush(quote(8));
    await vi.advanceTimersByTimeAsync(10_000);
    http.expectNone(detailUrl(7));
    await settle();
    expect(text()).toContain('Detail text 8');
  });

  it('destroying the panel while a retry is pending sends nothing more', async () => {
    const { fixture, http, settle } = setup(7);
    await settle();
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    http.expectOne(detailUrl(7)).error(new ProgressEvent('error'));
    fixture.destroy();
    await vi.advanceTimersByTimeAsync(10_000);
    http.expectNone(detailUrl(7));
  });
});

describe('QuoteDetail — content', () => {
  it('renders a long quote completely (no truncation in the panel)', async () => {
    const { http, el, settle } = setup(7);
    await settle();
    const long = 'It was the best of times, it was the worst of times, it was the age of wisdom. '.repeat(12).trim();
    http.expectOne(detailUrl(7)).flush(quote(7, long));
    await settle();
    expect(el.querySelector('blockquote')!.textContent).toBe(long);
  });
});

describe('QuoteDetail — long values and structure', () => {
  it('renders the complete 200-character author and 1000-character quote inside the one scrolling body', async () => {
    const { http, el, settle } = setup(1);
    await settle();
    http.expectOne(detailUrl(1)).flush({ id: 1, author: 'a'.repeat(200), text: 'b'.repeat(1000) });
    await settle();

    const body = el.querySelector('.detail-body')!;
    expect(body.querySelector('blockquote')!.textContent).toBe('b'.repeat(1000));
    expect(body.querySelector('.author-name')!.textContent).toBe('a'.repeat(200));
    expect(body.querySelector('.meta')!.textContent?.trim()).toBe('Quote #1');
    // The header (with Close) is outside the scrolling body, so it stays reachable however long the quote is.
    expect(el.querySelector('.detail-head button[aria-label="Close quote details"]')).not.toBeNull();
    expect(body.contains(el.querySelector('#quote-detail-title'))).toBe(false);
  });

  it('makes the scrolling body a focusable, named region so a keyboard can scroll a long quote', async () => {
    const { el, settle } = setup(1);
    await settle();
    const body = el.querySelector('.detail-body')!;
    expect(body.getAttribute('tabindex')).toBe('0');
    expect(body.getAttribute('role')).toBe('region');
    expect(body.getAttribute('aria-label')).toBe('Quote content');
  });
});

describe('QuoteDetail — request lifecycle', () => {
  it('cancels the request for A when B is selected, and only ever shows B', async () => {
    const { http, text, settle, setId } = setup(7);
    await settle();
    const a = http.expectOne(detailUrl(7));

    await setId(8);
    expect(a.cancelled).toBe(true); // not flushed: a cancelled request must never deliver
    http.expectOne(detailUrl(8)).flush(quote(8));
    await settle();
    expect(text()).toContain('Detail text 8');
    expect(text()).not.toContain('Detail text 7');
  });

  it('never renders the previous quote in the tick before toObservable publishes the new id', async () => {
    const { http, fixture, cmp, text, settle } = setup(7);
    await settle();
    http.expectOne(detailUrl(7)).flush(quote(7));
    await settle();
    expect(text()).toContain('Detail text 7');

    fixture.componentRef.setInput('id', '8'); // the stream has not seen 8 yet
    expect(cmp.view()).toEqual({ id: 8, kind: 'loading' });
    await settle();
    expect(text()).not.toContain('Detail text 7');
    http.expectOne(detailUrl(8)).flush(quote(8));
    await settle();
    expect(text()).toContain('Detail text 8');
  });

  it('Retry requests the CURRENT id, not the one that originally failed', async () => {
    const { http, settle, setId, retry } = setup(7);
    await settle();
    http.expectOne(detailUrl(7)).flush('x', { status: 500, statusText: 'Server Error' });
    await settle();

    await setId(8);
    http.expectOne(detailUrl(8)).flush('x', { status: 500, statusText: 'Server Error' });
    await settle();
    await retry();
    http.expectOne(detailUrl(8));
    http.expectNone(detailUrl(7));
  });

  it('reload() (the list Refresh path) shows loading immediately and then the fresh data', async () => {
    const { http, cmp, text, settle } = setup(7);
    await settle();
    http.expectOne(detailUrl(7)).flush(quote(7, 'before'));
    await settle();

    cmp.reload();
    expect(cmp.view()).toEqual({ id: 7, kind: 'loading' }); // old text is not shown while the refetch is pending
    http.expectOne(detailUrl(7)).flush(quote(7, 'after'));
    await settle();
    expect(text()).toContain('after');
    expect(text()).not.toContain('before');
  });

  it('cancels a pending request when the panel is destroyed (closed)', async () => {
    const { http, fixture, settle } = setup(7);
    await settle();
    const req = http.expectOne(detailUrl(7));
    fixture.destroy();
    expect(req.cancelled).toBe(true);
  });
});

describe('QuoteDetail — closing', () => {
  it('emits closed from the Close button and from Escape inside the panel, but not from Escape elsewhere', async () => {
    const { el, cmp, settle } = setup(7);
    await settle();
    let closes = 0;
    cmp.closed.subscribe(() => closes++);

    el.querySelector<HTMLButtonElement>('button[aria-label="Close quote details"]')!.click();
    expect(closes).toBe(1);

    el.querySelector('h2')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(closes).toBe(2);

    document.body.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true }));
    expect(closes).toBe(2); // Escape outside the panel is ignored
  });
});
