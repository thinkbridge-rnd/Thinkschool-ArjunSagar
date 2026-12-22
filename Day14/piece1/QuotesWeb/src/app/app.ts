import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  viewChild,
} from '@angular/core';
import { AuthControl } from './auth/auth-control';
import { QuoteCreate } from './quotes/quote-create';
import { QuoteExplorer } from './quotes/quote-explorer';

@Component({
  selector: 'app-root',
  imports: [AuthControl, QuoteCreate, QuoteExplorer],
  templateUrl: './app.html',
  styleUrl: './app.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  private readonly injector = inject(Injector);

  protected readonly explorer = viewChild.required(QuoteExplorer);
  private readonly create = viewChild.required(QuoteCreate);
  private readonly createDialog = viewChild.required<ElementRef<HTMLDialogElement>>('createDialog');
  private readonly addButton = viewChild.required<ElementRef<HTMLButtonElement>>('addButton');

  /** Set when the dialog closes because "View created quote" moves focus to the detail panel instead. */
  private focusHandledElsewhere = false;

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
    this.addButton().nativeElement.focus();
  }

  protected onViewCreated(id: number): void {
    this.focusHandledElsewhere = true;
    this.closeCreate();
    this.explorer().openQuote(id); // focuses the detail heading after it renders
  }
}
