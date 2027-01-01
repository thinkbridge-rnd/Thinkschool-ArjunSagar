import { HttpClient, HttpHeaders } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Subscription } from 'rxjs';
import { ApiError } from './api-error';
import { provideApiHttp } from './provide-api-http';
import { parseRetryAfter } from './retry.interceptor';

const URL = '/api/quotes?page=1&size=10';

function setup() {
  TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
  const http = TestBed.inject(HttpTestingController);
  const client = TestBed.inject(HttpClient);
  const result: { value?: unknown; error?: unknown } = {};
  const get = (url = URL): Subscription =>
    client.get(url).subscribe({ next: (v) => (result.value = v), error: (e: unknown) => (result.error = e) });
  const fail = (status: number, headers: Record<string, string> = {}, url = URL) =>
    status === 0
      ? http.expectOne(url).error(new ProgressEvent('error'))
      : http.expectOne(url).flush('x', { status, statusText: 'x', headers: new HttpHeaders(headers) });
  /** Advances to just before `ms`, checks nothing was sent, then to `ms`. */
  const waitExactly = async (ms: number, url = URL) => {
    await vi.advanceTimersByTimeAsync(ms - 1);
    http.expectNone(url);
    await vi.advanceTimersByTimeAsync(1);
  };
  return { http, client, result, get, fail, waitExactly };
}

describe('retryInterceptor', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('retries a transient GET failure after 500 ms, then 1000 ms, and delivers the eventual success', async () => {
    const { http, result, get, fail, waitExactly } = setup();
    get();
    fail(503);
    await waitExactly(500);
    fail(503);
    await waitExactly(1000);
    http.expectOne(URL).flush([{ id: 1, author: 'A', text: 'T' }]);
    expect(result.value).toEqual([{ id: 1, author: 'A', text: 'T' }]);
    expect(result.error).toBeUndefined();
  });

  it.each([0, 408, 429, 502, 503, 504])('retries GET on status %i', async (status) => {
    const { http, result, get, fail, waitExactly } = setup();
    get();
    fail(status);
    await waitExactly(500);
    http.expectOne(URL).flush([]);
    expect(result.value).toEqual([]);
  });

  it('gives up after two retries (three attempts) and reports the final failure as an ApiError', async () => {
    const { http, result, get, fail } = setup();
    get();
    fail(504);
    await vi.advanceTimersByTimeAsync(500);
    fail(504);
    await vi.advanceTimersByTimeAsync(1000);
    fail(504);
    await vi.advanceTimersByTimeAsync(60_000);
    http.expectNone(URL);
    expect(result.error).toBeInstanceOf(ApiError);
    expect(result.error).toMatchObject({ kind: 'unavailable', status: 504 });
  });

  it.each([400, 401, 403, 404, 409, 422, 500])('does not retry GET on status %i', async (status) => {
    const { http, result, get, fail } = setup();
    get();
    fail(status);
    await vi.advanceTimersByTimeAsync(60_000);
    http.expectNone(URL);
    expect(result.error).toMatchObject({ status });
  });

  it.each(['HEAD', 'POST', 'PUT', 'PATCH', 'DELETE'])('never retries %s, even on a transient status', async (method) => {
    const { http, client } = setup();
    let error: unknown;
    client.request(method, '/api/quotes', { body: {} }).subscribe({ error: (e: unknown) => (error = e) });
    http.expectOne('/api/quotes').flush('x', { status: 503, statusText: 'x' });
    await vi.advanceTimersByTimeAsync(60_000);
    http.expectNone('/api/quotes');
    expect(error).toMatchObject({ status: 503 });
  });

  describe('Retry-After', () => {
    it('waits the delay-seconds the server asked for when that is longer than the backoff', async () => {
      const { http, get, fail, waitExactly } = setup();
      get();
      fail(429, { 'Retry-After': '3' });
      await waitExactly(3000);
      http.expectOne(URL).flush([]);
    });

    it('keeps the backoff when Retry-After is shorter (0)', async () => {
      const { http, get, fail, waitExactly } = setup();
      get();
      fail(503, { 'Retry-After': '0' });
      await waitExactly(500);
      http.expectOne(URL).flush([]);
    });

    it('honours an HTTP-date', async () => {
      vi.setSystemTime(new Date('2026-12-23T10:00:00Z'));
      const { http, get, fail, waitExactly } = setup();
      get();
      fail(503, { 'Retry-After': 'Wed, 23 Dec 2026 10:00:02 GMT' });
      await waitExactly(2000);
      http.expectOne(URL).flush([]);
    });

    it('does not retry, and does not retry early, when the server asks for more than the 4 s cap', async () => {
      const { http, result, get, fail } = setup();
      get();
      fail(503, { 'Retry-After': '5' });
      await vi.advanceTimersByTimeAsync(60_000);
      http.expectNone(URL);
      expect(result.error).toMatchObject({ kind: 'unavailable', status: 503 });
    });

    it('sends nothing more when the gateway reports an open circuit (503, Retry-After: 15)', async () => {
      const { http, result, get, fail } = setup();
      get();
      fail(503, { 'Retry-After': '15' });
      await vi.advanceTimersByTimeAsync(60_000);
      http.expectNone(URL);
      expect(result.error).toMatchObject({ kind: 'unavailable', status: 503 });
    });

    it('ignores an invalid value and uses the backoff', async () => {
      const { http, get, fail, waitExactly } = setup();
      get();
      fail(503, { 'Retry-After': 'soon' });
      await waitExactly(500);
      http.expectOne(URL).flush([]);
    });

    it.each([
      ['2', 2000],
      [' 4 ', 4000],
      ['0', 0],
      ['Wed, 23 Dec 2026 10:00:03 GMT', 3000],
      ['Wed, 23 Dec 2026 09:00:00 GMT', 0], // in the past
      ['-1', null],
      ['1.5', null],
      ['+2', null],
      ['soon', null],
      ['2026-12-23T10:00:03Z', null],
      ['', null],
    ])('parseRetryAfter(%j) is %s ms', (value, expected) => {
      expect(parseRetryAfter(value, Date.parse('2026-12-23T10:00:00Z'))).toBe(expected);
    });
  });

  describe('cancellation', () => {
    it('unsubscribing during an attempt cancels the request and nothing is retried', async () => {
      const { http, get } = setup();
      const sub = get();
      const req = http.expectOne(URL);
      sub.unsubscribe();
      expect(req.cancelled).toBe(true);
      await vi.advanceTimersByTimeAsync(60_000);
      http.expectNone(URL);
    });

    it('unsubscribing while waiting to retry cancels the timer: no further attempt is sent', async () => {
      const { http, get, fail } = setup();
      const sub = get();
      fail(503);
      await vi.advanceTimersByTimeAsync(250);
      sub.unsubscribe();
      expect(vi.getTimerCount()).toBe(0);
      await vi.advanceTimersByTimeAsync(60_000);
      http.expectNone(URL);
    });
  });
});
