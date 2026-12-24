import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, NavigationError, NavigationStart, Router, RouterOutlet } from '@angular/router';
import { AuthControl } from './auth/auth-control';
import { leaveQuoteOnSignOut } from './auth/leave-on-sign-out';
import { QuoteCreate } from './quotes/quote-create';
import { QuoteExplorer } from './quotes/quote-explorer';

@Component({
  selector: 'app-root',
  imports: [AuthControl, QuoteCreate, RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly injector = inject(Injector);

  private readonly router = inject(Router);

  /** The routed quotes page; null on /sign-in and unknown URLs, which show neither the page heading nor Add quote. */
  protected readonly explorer = signal<QuoteExplorer | null>(null);
  /** The URL that could not be opened, typically because its lazy chunk could not be downloaded. */
  protected readonly navigationFailed = signal<string | null>(null);
  private readonly create = viewChild.required(QuoteCreate);
  private readonly createDialog = viewChild.required<ElementRef<HTMLDialogElement>>('createDialog');
  private readonly addButton = viewChild<ElementRef<HTMLButtonElement>>('addButton');
  private readonly pageTitle = viewChild<ElementRef<HTMLElement>>('pageTitle');

  /** Set when the dialog closes because "View created quote" moves focus to the detail panel instead. */
  private focusHandledElsewhere = false;
  private firstPage = true;

  constructor() {
    leaveQuoteOnSignOut();
    this.router.events.pipe(takeUntilDestroyed()).subscribe((e) => {
      if (e instanceof NavigationError) this.navigationFailed.set(e.url);
      else if (e instanceof NavigationStart || e instanceof NavigationEnd) this.navigationFailed.set(null);
    });
  }

  protected onPageActivate(page: unknown): void {
    const explorer = page instanceof QuoteExplorer ? page : null;
    this.explorer.set(explorer);
    // Arriving from another page (e.g. "Back to quotes") would leave focus on nothing. An opened quote takes it itself.
    if (explorer && !this.firstPage && !explorer.detailOpen()) {
      afterNextRender(() => this.pageTitle()?.nativeElement.focus(), { injector: this.injector });
    }
    this.firstPage = false;
  }

  protected onPageDeactivate(): void {
    this.explorer.set(null);
    this.createDialog().nativeElement.close(); // Back can leave the page behind an open dialog; the draft is kept
  }

  protected retryNavigation(url: string): void {
    void this.router.navigateByUrl(url);
  }

  /**
   * Opens the Add-quote panel as a modal <dialog>. The QuoteCreate component stays mounted while the dialog is closed,
   * so a half-written quote survives closing and reopening (and any authentication failure).
   */
  protected openCreate(): void {
    this.create().clearOutcome();
    this.createDialog().nativeElement.showModal();
    afterNextRender(() => this.create().focusFirstField(), { injector: this.injector });
  }

  protected closeCreate(): void {
    this.createDialog().nativeElement.close(); // fires (close) → onCreateClosed()
  }

  /** Close button, Escape, or View created quote. Focus returns to "Add quote" unless it has somewhere better to go. */
  protected onCreateClosed(): void {
    if (this.focusHandledElsewhere) {
      this.focusHandledElsewhere = false;
      return;
    }
    this.addButton()?.nativeElement.focus();
  }

  protected onViewCreated(id: number): void {
    this.focusHandledElsewhere = true;
    this.closeCreate();
    this.explorer()?.openQuote(id); // the detail heading takes focus once it is open
  }
}
