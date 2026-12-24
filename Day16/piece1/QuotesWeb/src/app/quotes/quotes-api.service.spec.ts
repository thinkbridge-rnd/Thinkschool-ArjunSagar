import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { QuotesApiService } from './quotes-api.service';
import { ApiError } from '../http/api-error';
import { provideApiHttp } from '../http/provide-api-http';

describe('QuotesApiService', () => {
  it('issues GET /api/quotes with page and size params and returns the bare array', () => {
    TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    let result: unknown;

    TestBed.inject(QuotesApiService).getPage(3, 10).subscribe((q) => (result = q));

    const req = http.expectOne('/api/quotes?page=3&size=10');
    expect(req.request.method).toBe('GET');
    req.flush([{ id: 21, author: 'A', text: 'T' }]);
    expect(result).toEqual([{ id: 21, author: 'A', text: 'T' }]);
    http.verify();
  });

  it('getQuote issues GET /api/quotes/{id} and returns the typed quote', () => {
    TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    let result: unknown;

    TestBed.inject(QuotesApiService).getQuote(42).subscribe((q) => (result = q));

    const req = http.expectOne('/api/quotes/42');
    expect(req.request.method).toBe('GET');
    req.flush({ id: 42, author: 'A', text: 'T' });
    expect(result).toEqual({ id: 42, author: 'A', text: 'T' });
    http.verify();
  });

  it('getQuote surfaces a 404 (missing or deleted quote) as an HTTP error', () => {
    TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    let status: number | undefined;

    TestBed.inject(QuotesApiService).getQuote(9).subscribe({ error: (e: { status: number }) => (status = e.status) });

    http.expectOne('/api/quotes/9').flush('', { status: 404, statusText: 'Not Found' });
    expect(status).toBe(404);
  });

  it('createQuote issues POST /api/quotes with the body (no header of its own) and returns the created quote', () => {
    TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    let result: unknown;

    TestBed.inject(QuotesApiService)
      .createQuote({ author: 'Ada', text: 'Hello' })
      .subscribe((q) => (result = q));

    const req = http.expectOne('/api/quotes');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ author: 'Ada', text: 'Hello' });
    // Signed out here: the token is authInterceptor's job (auth.interceptor.spec.ts), never the service's.
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({ id: 7, author: 'Ada', text: 'Hello' }, { status: 201, statusText: 'Created' });
    expect(result).toEqual({ id: 7, author: 'Ada', text: 'Hello' });
    http.verify();
  });

  it.each([400, 401, 403])('createQuote surfaces HTTP %i as an ApiError with that status', (status) => {
    TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    let got: unknown;

    TestBed.inject(QuotesApiService)
      .createQuote({ author: 'A', text: 'T' })
      .subscribe({ error: (e: unknown) => (got = e) });

    http.expectOne('/api/quotes').flush({}, { status, statusText: 'x' });
    expect(got).toBeInstanceOf(ApiError);
    expect((got as ApiError).status).toBe(status);
  });
});
