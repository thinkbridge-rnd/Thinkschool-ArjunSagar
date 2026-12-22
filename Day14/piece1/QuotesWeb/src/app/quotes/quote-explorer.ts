import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DOCUMENT,
  ElementRef,
  Injector,
  OnInit,
  afterNextRender,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, map, of, switchMap } from 'rxjs';
import { initials } from './initials';
import { QuoteDetail } from './quote-detail';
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
  imports: [QuoteDetail],
  templateUrl: './quote-explorer.html',
  styleUrl: './quote-explorer.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteExplorer implements OnInit {
  private readonly api = inject(QuotesApiService);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly detail = viewChild(QuoteDetail);
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected readonly pageSize = PAGE_SIZE;
  protected readonly initials = initials;

  // Source signals.
  readonly quotes = signal<Quote[]>([]);
  readonly searchTerm = signal('');
  /** The page whose quotes are currently held in `quotes`; committed only when a response succeeds. */
  readonly page = signal(1);
  /** The page most recently requested. After a failure this is the page Retry repeats. */
  readonly targetPage = signal(1);
  readonly status = signal<Status>('loading');
  readonly errorMessage = signal('');
  /** The quote shown in the detail panel. Independent of the list's request state. */
  readonly selectedId = signal<number | null>(null);
  /** The quote whose button opened the panel; focus returns to it when the panel is closed. */
  private openedFrom: number | null = null;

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
    if (!this.canGoPrevious()) return;
    this.selectedId.set(null); // the quotes on screen change, so the panel closes (its request is cancelled)
    this.load(this.page() - 1);
  }

  protected next(): void {
    if (!this.canGoNext()) return;
    this.selectedId.set(null);
    this.load(this.page() + 1);
  }

  /** Repeats the last requested page, keeping the search term. Used by the list's Retry. */
  protected reload(): void {
    this.load(this.targetPage());
  }

  /** The toolbar's Refresh: reloads the list and, if a quote is open, re-fetches that quote too. */
  protected refresh(): void {
    this.reload();
    this.detail()?.reload();
  }

  /**
   * Called by the host after a quote was created: re-requests the page the list is on (or is loading). Search term,
   * page number and the open detail panel are signals this does not touch, so all three survive. The new quote may
   * be on a later page, which is why the host also offers "View created quote".
   */
  reloadAfterCreate(): void {
    this.load(this.targetPage());
  }

  /** Opens a quote's detail panel by id (the panel fetches it itself, so it works for quotes not on this page). */
  openQuote(id: number): void {
    this.select(id);
  }

  protected select(id: number): void {
    this.openedFrom = id;
    this.selectedId.set(id); // selecting the open quote again does not re-fetch; it only moves focus to the panel
    afterNextRender(() => this.detail()?.focusHeading(), { injector: this.injector });
  }

  /** Close button or Escape inside the panel. Returns focus to the opening card, or to the search box if it is gone. */
  protected close(): void {
    const from = this.openedFrom;
    this.openedFrom = null;
    this.selectedId.set(null);
    afterNextRender(() => this.restoreFocus(from), { injector: this.injector });
  }

  private restoreFocus(id: number | null): void {
    const card =
      id === null ? null : this.host.nativeElement.querySelector<HTMLButtonElement>(`button[data-quote-id="${id}"]`);
    (card ?? this.searchInput()?.nativeElement)?.focus();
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
