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
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { Subject, catchError, filter, map, of, switchMap } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { ApiError } from '../http/api-error';
import { initials } from './initials';
import type { QuoteDetail } from './quote-detail'; // type only: a value import would end its lazy loading
import { parseQuoteId } from './quote-id';
import { QuoteListState } from './quote-list-state';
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
  imports: [RouterLink, RouterOutlet],
  templateUrl: './quote-explorer.html',
  styleUrl: './quote-explorer.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteExplorer implements OnInit {
  private readonly api = inject(QuotesApiService);
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly listState = inject(QuoteListState);
  protected readonly auth = inject(AuthService);
  /** The routed detail component, while one is active. */
  private detail: QuoteDetail | null = null;
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected readonly pageSize = PAGE_SIZE;
  protected readonly initials = initials;

  // Source signals.
  readonly quotes = signal<Quote[]>([]);
  readonly searchTerm = this.listState.searchTerm;
  /** The page whose quotes are currently held in `quotes`; committed only when a response succeeds. */
  readonly page = signal(1);
  /** The page most recently requested. After a failure this is the page Retry repeats. */
  readonly targetPage = this.listState.targetPage;
  readonly status = signal<Status>('loading');
  readonly errorMessage = signal('');
  /** The `:id` of the open child route exactly as in the URL (it may be invalid), or null when none is open. */
  private readonly openParam = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map(() => this.readOpenParam()),
    ),
    { initialValue: this.readOpenParam() },
  );
  /** True while the detail panel is shown. Never when signed out: the outlet is then not rendered at all. */
  readonly detailOpen = computed(() => this.auth.isSignedIn() && this.openParam() !== null);
  /** The quote shown in the detail panel. The URL is the only source; independent of the list's request state. */
  readonly selectedId = computed(() => (this.detailOpen() ? parseQuoteId(this.openParam()) : null));
  /** Set by the panel's Close button and Escape: the next time the panel is gone, focus returns to its card. */
  private closeRequested = false;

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

    let previousParam: string | null = null;
    effect(() => {
      const param = this.openParam();
      untracked(() => {
        if (param !== previousParam) this.onOpenParamChange(previousParam, param);
        previousParam = param;
      });
    });

    // The one other side effect: keep the browser tab title in step with what is on screen. While a request is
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
    this.load(this.targetPage()); // page 1, or the page the user left to sign in
  }

  protected onDetailActivate(detail: unknown): void {
    this.detail = detail as QuoteDetail;
    this.detail.closed.subscribe(() => this.close()); // ends with the component
  }

  protected previous(): void {
    if (!this.canGoPrevious()) return;
    this.leaveDetail(); // the quotes on screen change, so the panel closes (its request is cancelled)
    this.load(this.page() - 1);
  }

  protected next(): void {
    if (!this.canGoNext()) return;
    this.leaveDetail();
    this.load(this.page() + 1);
  }

  /** Repeats the last requested page, keeping the search term. Used by the list's Retry. */
  protected reload(): void {
    this.load(this.targetPage());
  }

  /** The toolbar's Refresh: reloads the list and, if a quote is open, re-fetches that quote too. */
  protected refresh(): void {
    this.reload();
    if (this.detailOpen()) this.detail?.reload();
  }

  /**
   * Called by the host after a quote was created: re-requests the page the list is on (or is loading). Search term,
   * page number and the open detail panel are state this does not touch, so all three survive. The new quote may
   * be on a later page, which is why the host also offers "View created quote".
   */
  reloadAfterCreate(): void {
    this.load(this.targetPage());
  }

  /** Opens a quote's detail panel by id (the panel fetches it itself, so it works for quotes not on this page). */
  openQuote(id: number): void {
    this.focusIfOpen(id);
    void this.router.navigate(['/quotes', id]);
  }

  /** The router ignores a link to the quote that is already open (no re-fetch); it still moves focus to the panel. */
  protected focusIfOpen(id: number): void {
    if (this.selectedId() === id) this.focusDetail();
  }

  /** Close button or Escape inside the panel. Returns focus to the quote's card, or to the search box if it is gone. */
  private close(): void {
    this.closeRequested = true;
    this.leaveDetail();
  }

  /**
   * Back to the list alone. With no quote open there may still be one on its way (its guard passed, its chunk is loading):
   * that navigation is aborted, or it would open over the page the user has since moved to (review finding R1).
   */
  private leaveDetail(): void {
    if (this.detailOpen()) void this.router.navigate(['/quotes']); // supersedes any pending navigation
    else this.router.currentNavigation()?.abort();
  }

  /**
   * Read from the snapshot tree, not from `route.firstChild`: when the page is entered directly at a quote (returning from
   * sign-in), this component is created before its child ActivatedRoute has been given a snapshot (correction C1).
   */
  private readOpenParam(): string | null {
    return this.route.snapshot.firstChild?.paramMap.get('id') ?? null;
  }

  private focusDetail(): void {
    afterNextRender(() => this.detail?.focusHeading(), { injector: this.injector });
  }

  /**
   * Focus follows the panel, however it was opened or closed (card, Back/Forward, returning from sign-in). Closing moves
   * focus only when the user closed the panel itself, or Back removed the element that had it: never away from a control
   * the user is on, such as Next or the header's Sign in.
   */
  private onOpenParamChange(previous: string | null, current: string | null): void {
    if (current !== null) {
      this.focusDetail();
      return;
    }
    if (previous === null) return;
    const byHistory = this.router.lastSuccessfulNavigation()?.trigger === 'popstate';
    const closed = this.closeRequested;
    this.closeRequested = false;
    afterNextRender(
      () => {
        const lost = this.document.activeElement === null || this.document.activeElement === this.document.body;
        if (closed || (byHistory && lost)) this.restoreFocus(parseQuoteId(previous));
      },
      { injector: this.injector },
    );
  }

  private restoreFocus(id: number | null): void {
    const card =
      id === null ? null : this.host.nativeElement.querySelector<HTMLAnchorElement>(`a[data-quote-id="${id}"]`);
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
  return e instanceof ApiError ? e.message : 'The Quotes API could not be reached.';
}
