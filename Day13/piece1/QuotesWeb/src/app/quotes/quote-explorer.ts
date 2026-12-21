import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, DOCUMENT, OnInit, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, map, of, switchMap } from 'rxjs';
import { Quote } from './quote.model';
import { QuotesApiService } from './quotes-api.service';

export const PAGE_SIZE = 10;

type Status = 'loading' | 'success' | 'error';
type ViewState = 'loading' | 'error' | 'empty' | 'noMatches' | 'list';
type LoadResult =
  | { ok: true; page: number; quotes: Quote[] }
  | { ok: false; page: number; message: string };

@Component({
  selector: 'app-quote-explorer',
  templateUrl: './quote-explorer.html',
  styleUrl: './quote-explorer.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteExplorer implements OnInit {
  private readonly api = inject(QuotesApiService);
  private readonly document = inject(DOCUMENT);

  protected readonly pageSize = PAGE_SIZE;

  // Source signals.
  readonly quotes = signal<Quote[]>([]);
  readonly searchTerm = signal('');
  /** The page whose quotes are currently held in `quotes`; committed only when a response succeeds. */
  readonly page = signal(1);
  /** The page most recently requested. After a failure this is the page Retry repeats. */
  readonly targetPage = signal(1);
  readonly status = signal<Status>('loading');
  readonly errorMessage = signal('');

  // Derived state.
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
  /** No total count exists, so a full page is the only hint that another page may follow. */
  readonly canGoNext = computed(() => this.status() === 'success' && this.quotes().length === PAGE_SIZE);
  readonly view = computed<ViewState>(() => {
    if (this.status() === 'loading') return 'loading';
    if (this.status() === 'error') return 'error';
    if (this.quotes().length === 0) return 'empty';
    return this.matchCount() === 0 ? 'noMatches' : 'list';
  });

  private readonly requests = new Subject<number>();

  constructor() {
    this.requests
      .pipe(
        // switchMap cancels the in-flight HTTP call when a newer request arrives; the catchError
        // inside keeps this stream alive after a failure so Retry/Refresh keep working.
        switchMap((page) =>
          this.api.getPage(page, PAGE_SIZE).pipe(
            map((quotes): LoadResult => ({ ok: true, page, quotes })),
            catchError((e: unknown) => of<LoadResult>({ ok: false, page, message: describeError(e) })),
          ),
        ),
        takeUntilDestroyed(),
      )
      .subscribe((result) => {
        if (result.ok) {
          this.quotes.set(result.quotes);
          this.page.set(result.page);
          this.errorMessage.set('');
          this.status.set('success');
        } else {
          this.errorMessage.set(result.message);
          this.status.set('error');
        }
      });

    // The one external side effect: keep the browser tab title in step with what is on screen. While a request is
    // pending or has failed, the screen shows the requested page, so the title uses targetPage(); a successful
    // result shows the committed page() and the matching count.
    effect(() => {
      const status = this.status();
      if (status === 'loading') {
        this.document.title = `Loading quotes · Page ${this.targetPage()} · Quotes Explorer`;
      } else if (status === 'error') {
        this.document.title = `Quotes unavailable · Page ${this.targetPage()} · Quotes Explorer`;
      } else {
        const count = this.matchCount();
        this.document.title = `${count} ${count === 1 ? 'quote' : 'quotes'} · Page ${this.page()} · Quotes Explorer`;
      }
    });
  }

  ngOnInit(): void {
    this.load(1);
  }

  protected previous(): void {
    if (this.canGoPrevious()) this.load(this.page() - 1);
  }

  protected next(): void {
    if (this.canGoNext()) this.load(this.page() + 1);
  }

  /** Refresh and Retry both repeat the last requested page, keeping the search term. */
  protected reload(): void {
    this.load(this.targetPage());
  }

  protected onSearch(event: Event): void {
    this.searchTerm.set((event.target as HTMLInputElement).value);
  }

  protected clearSearch(): void {
    this.searchTerm.set('');
  }

  private load(page: number): void {
    this.targetPage.set(page);
    this.status.set('loading');
    this.requests.next(page);
  }
}

function describeError(e: unknown): string {
  if (e instanceof HttpErrorResponse && e.status > 0) {
    return `The Quotes API responded with an error (HTTP ${e.status}).`;
  }
  return 'The Quotes API could not be reached.';
}
