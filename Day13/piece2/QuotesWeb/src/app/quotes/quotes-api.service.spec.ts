import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { QuotesApiService } from './quotes-api.service';

describe('QuotesApiService', () => {
  it('issues GET /api/quotes with page and size params and returns the bare array', () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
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
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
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
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    let status: number | undefined;

    TestBed.inject(QuotesApiService).getQuote(9).subscribe({ error: (e: { status: number }) => (status = e.status) });

    http.expectOne('/api/quotes/9').flush('', { status: 404, statusText: 'Not Found' });
    expect(status).toBe(404);
  });
});
