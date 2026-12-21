import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Quote } from './quote.model';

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
}
