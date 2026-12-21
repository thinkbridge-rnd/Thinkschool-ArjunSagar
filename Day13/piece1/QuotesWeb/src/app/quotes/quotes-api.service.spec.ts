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
});
