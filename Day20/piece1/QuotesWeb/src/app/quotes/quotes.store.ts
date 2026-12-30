import { Injectable, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subject, catchError, map, of, switchMap } from 'rxjs';
import { ApiError } from '../http/api-error';
import { QuoteListState } from './quote-list-state';
import { Quote } from './quote.model';
import { QuotesApiService } from './quotes-api.service';

export const PAGE_SIZE = 10;

export type QuotesView = 'loading' | 'error' | 'empty' | 'noMatches' | 'list';

/** One successful response of GET /api/quotes. Replaced as a whole, so a page number never describes other quotes. */
interface LoadedPage {
  readonly page: number;
  readonly quotes: readonly Quote[];
}

/** The latest request. A failure message exists only while the latest request has failed. */
type RequestState =
  | { readonly kind: 'loading' }
  | { readonly kind: 'success' }
  | { readonly kind: 'error'; readonly message: string };

type LoadResult =
  | { readonly ok: true; readonly loaded: LoadedPage }
  | { readonly ok: false; readonly message: string };

/**
 * State of the quote list: the loaded page, the latest request, the search filter and what follows from them.
 *
 * Scope: provided by QuoteExplorer, so it lives exactly as long as the page. Leaving the page destroys it, which ends its
 * request and any pending retry; coming back creates a new store that loads fresh data. The requested page and the search
 * term are kept in QuoteListState and survive.
 *
 * Every write goes through a method. The signals are read-only at runtime (no `set`); that quotes cannot be changed in
 * place is enforced by their `readonly` types only, at compile time.
 *
 * It does not know about the router, focus, the open quote or the creation form: those stay with their owners.
 */
@Injectable()
export class QuotesStore {
  readonly #api = inject(QuotesApiService);
  readonly #position = inject(QuoteListState);

  readonly #loaded = signal<LoadedPage>({ page: 1, quotes: [] });
  readonly #request = signal<RequestState>({ kind: 'loading' });
  readonly #requests = new Subject<number>();

  /** The page most recently requested. After a failure this is the page load() repeats. */
  readonly targetPage = this.#position.targetPage;
  readonly searchTerm = this.#position.searchTerm;

  /** The last page that loaded successfully, and its quotes. A failed request changes neither. */
  readonly page = computed(() => this.#loaded().page);
  readonly quotes = computed(() => this.#loaded().quotes);

  readonly status = computed(() => this.#request().kind);
  readonly errorMessage = computed(() => {
    const request = this.#request();
    return request.kind === 'error' ? request.message : '';
  });

  /** The API has no search parameter: this filters the loaded page only. */
  readonly filteredQuotes = computed(() => {
    const term = this.searchTerm().trim().toLowerCase();
    const all = this.quotes();
    return term
      ? all.filter((q) => q.author.toLowerCase().includes(term) || q.text.toLowerCase().includes(term))
      : all;
  });
  readonly matchCount = computed(() => this.filteredQuotes().length);
  readonly hasSearch = computed(() => this.searchTerm().trim().length > 0);

  readonly canGoPrevious = computed(() => this.status() === 'success' && this.page() > 1);
  /** The API sends no total count, so a full page is the only hint that another page may follow. */
  readonly canGoNext = computed(() => this.status() === 'success' && this.quotes().length === PAGE_SIZE);

  readonly view = computed<QuotesView>(() => {
    const status = this.status();
    if (status !== 'success') return status;
    if (this.quotes().length === 0) return 'empty';
    return this.matchCount() === 0 ? 'noMatches' : 'list';
  });

  constructor() {
    this.#requests
      .pipe(
        // The latest request wins. switchMap unsubscribes from the previous one, so its response can no longer reach this
        // store and its retry timer is dropped; the browser aborts it, but the server may still finish processing it.
        switchMap((page) => this.#fetch(page)),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        if (result.ok) {
          this.#loaded.set(result.loaded);
          this.#request.set({ kind: 'success' });
        } else {
          this.#request.set({ kind: 'error', message: result.message });
        }
      });
  }

  /**
   * Requests the target page: the first load, Refresh, Retry, and after a quote was created. It always sends a new request,
   * even while one is pending: the pending one may have been answered before the change, or be waiting to retry.
   *
   * A created quote is never inserted here. The API orders by id, so it belongs on the last page, which is usually not
   * this one, and only the server knows which quotes a page holds.
   */
  load(): void {
    this.#request.set({ kind: 'loading' });
    this.#requests.next(this.targetPage());
  }

  /** Requests the next page. Returns false, and does nothing, when there is none to go to or a request is pending. */
  nextPage(): boolean {
    return this.canGoNext() && this.#goTo(this.page() + 1);
  }

  /** Requests the previous page. Returns false, and does nothing, on page 1 or while a request is pending. */
  previousPage(): boolean {
    return this.canGoPrevious() && this.#goTo(this.page() - 1);
  }

  /** Filters the loaded page; no request. During a request it applies to whatever that request loads. */
  search(term: string): void {
    this.#position.setSearchTerm(term);
  }

  clearSearch(): void {
    this.search('');
  }

  #goTo(page: number): true {
    this.#position.setTargetPage(page);
    this.load();
    return true;
  }

  /** Never fails: an error becomes a result, so the request stream survives it and Retry works. */
  #fetch(page: number): Observable<LoadResult> {
    return this.#api.getPage(page, PAGE_SIZE).pipe(
      map((quotes): LoadResult => ({ ok: true, loaded: { page, quotes } })),
      catchError((e: unknown) => of<LoadResult>({ ok: false, message: describeError(e) })),
    );
  }
}

function describeError(e: unknown): string {
  return e instanceof ApiError ? e.message : 'The Quotes API could not be reached.';
}
