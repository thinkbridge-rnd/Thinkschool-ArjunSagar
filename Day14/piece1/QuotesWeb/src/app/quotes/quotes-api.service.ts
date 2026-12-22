import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CreateQuoteRequest, Quote } from './quote.model';

@Injectable({ providedIn: 'root' })
export class QuotesApiService {
  private readonly http = inject(HttpClient);

  /**
   * GET /api/quotes?page={page}&size={size}. The API is public and returns a bare JSON array
   * (no envelope, no total count). A page past the end is HTTP 200 with [].
   */
  getPage(page: number, size: number): Observable<Quote[]> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http.get<Quote[]>('/api/quotes', { params });
  }

  /**
   * GET /api/quotes/{id}. Public. 200 with one quote, or 404 when the id does not exist or the quote was
   * soft-deleted (the same status for both). The body has the same id/author/text fields as a list item.
   */
  getQuote(id: number): Observable<Quote> {
    return this.http.get<Quote>(`/api/quotes/${id}`);
  }

  /**
   * POST /api/quotes. Requires a bearer token whose user holds the quotes.write scope (policy can-edit-quotes).
   * 201 with the created { id, author, text }; 400 (problem+json with errors.author / errors.text), 401 (no or
   * invalid token) and 403 (no write permission) surface as HttpErrorResponse. The token is passed explicitly for
   * now; the interceptor task will move it into an HttpInterceptor.
   */
  createQuote(body: CreateQuoteRequest, accessToken: string): Observable<Quote> {
    const headers = new HttpHeaders({ Authorization: `Bearer ${accessToken}` });
    return this.http.post<Quote>('/api/quotes', body, { headers });
  }
}
