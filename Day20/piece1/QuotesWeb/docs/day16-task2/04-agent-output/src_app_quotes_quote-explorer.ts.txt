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
  untracked,
  viewChild,
} from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from '../auth/auth.service';
import { initials } from './initials';
import type { QuoteDetail } from './quote-detail'; // type only: a value import would end its lazy loading
import { parseQuoteId } from './quote-id';
import { QuotesStore } from './quotes.store';

/** The /quotes page: shows the list held by QuotesStore and coordinates it with the quote opened by the child route. */
@Component({
  selector: 'app-quote-explorer',
  imports: [RouterLink, RouterOutlet],
  providers: [QuotesStore], // one store per page visit: it ends, with its requests, when the page is left
  templateUrl: './quote-explorer.html',
  styleUrl: './quote-explorer.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteExplorer implements OnInit {
  private readonly document = inject(DOCUMENT);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  protected readonly auth = inject(AuthService);
  /** Owns everything about the list. This component keeps only what concerns the open quote, focus and the tab title. */
  protected readonly store = inject(QuotesStore);
  /** The routed detail component, while one is active. */
  private detail: QuoteDetail | null = null;
  private readonly searchInput = viewChild<ElementRef<HTMLInputElement>>('searchInput');

  protected readonly initials = initials;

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

  constructor() {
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
      const status = this.store.status();
      if (status === 'loading') {
        this.document.title = `Loading quotes · Page ${this.store.targetPage()} · Quotes Explorer`;
      } else if (status === 'error') {
        this.document.title = `Quotes unavailable · Page ${this.store.targetPage()} · Quotes Explorer`;
      } else {
        const count = this.store.matchCount();
        this.document.title = `${count} ${count === 1 ? 'quote' : 'quotes'} · Page ${this.store.page()} · Quotes Explorer`;
      }
    });
  }

  ngOnInit(): void {
    this.store.load(); // page 1, or the page the user left to sign in
  }

  protected onDetailActivate(detail: unknown): void {
    this.detail = detail as QuoteDetail;
    this.detail.closed.subscribe(() => this.close()); // ends with the component
  }

  /**
   * When the page really changes, the panel closes (its request is cancelled) and a quote that is still being opened is
   * abandoned. When the store ignores the action, nothing on screen changes, so neither happens.
   */
  protected previous(): void {
    if (this.store.previousPage()) this.leaveDetail();
  }

  protected next(): void {
    if (this.store.nextPage()) this.leaveDetail();
  }

  /** The toolbar's Refresh: reloads the list and, if a quote is open, re-fetches that quote too. */
  protected refresh(): void {
    this.store.load();
    if (this.detailOpen()) this.detail?.reload();
  }

  /**
   * Called by the host after a quote was created. Search term, page number and the open detail panel all survive. The new
   * quote may be on a later page, which is why the host also offers "View created quote".
   */
  reloadAfterCreate(): void {
    this.store.load();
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
    this.store.search((event.target as HTMLInputElement).value);
  }
}
