import { ChangeDetectionStrategy, Component, ElementRef, computed, inject, input, output, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Subject, catchError, map, merge, of, startWith, switchMap } from 'rxjs';
import { ApiError } from '../http/api-error';
import { initials } from './initials';
import { parseQuoteId } from './quote-id';
import { Quote } from './quote.model';
import { QuotesApiService } from './quotes-api.service';

/** Every state is tagged with the id it belongs to, so a state can never be shown for a different quote. */
type DetailState =
  | { id: null; kind: 'invalid' }
  | { id: number; kind: 'loading' }
  | { id: number; kind: 'success'; quote: Quote }
  | { id: number; kind: 'notFound' }
  | { id: number; kind: 'error'; message: string };

const INVALID: DetailState = { id: null, kind: 'invalid' };

/** The /quotes/:id route. Lazy-loaded: never import it as a value (see app.routes.ts). */
@Component({
  selector: 'app-quote-detail',
  templateUrl: './quote-detail.html',
  styleUrl: './quote-detail.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteDetail {
  private readonly api = inject(QuotesApiService);
  protected readonly initials = initials;

  /** The `:id` route parameter (bound by withComponentInputBinding); null when it is not a valid quote id. */
  readonly quoteId = input.required({ alias: 'id', transform: parseQuoteId });
  /** Close button or Escape. QuoteExplorer, which owns the outlet, navigates and restores focus. */
  readonly closed = output<void>();

  private readonly heading = viewChild<ElementRef<HTMLElement>>('heading');
  private readonly retries = new Subject<void>();

  /**
   * The latest result of the request stream. toObservable() publishes quoteId changes one change-detection tick
   * late, so this can briefly still hold the previous quote's state; `view` below never shows it for another id.
   * switchMap cancels the in-flight request when a new id (or a retry) arrives, and catchError sits inside it so
   * a failure does not end the stream. An invalid id sends no request, and cancels the previous one the same way.
   */
  private readonly loaded = toSignal(
    merge(toObservable(this.quoteId), this.retries.pipe(map(() => this.quoteId()))).pipe(
      switchMap((id) =>
        id === null
          ? of(INVALID)
          : this.api.getQuote(id).pipe(
              map((quote): DetailState => ({ id, kind: 'success', quote })),
              catchError((e: unknown) =>
                of<DetailState>(
                  e instanceof ApiError && e.kind === 'notFound'
                    ? { id, kind: 'notFound' }
                    : { id, kind: 'error', message: describeError(e) },
                ),
              ),
              startWith<DetailState>({ id, kind: 'loading' }),
            ),
      ),
    ),
    { initialValue: null },
  );

  /** What is on screen: the loaded state only if it belongs to the current id, otherwise loading. */
  readonly view = computed<DetailState>(() => {
    const id = this.quoteId();
    if (id === null) return INVALID;
    const state = this.loaded();
    return state !== null && state.id === id ? state : { id, kind: 'loading' };
  });
  readonly quote = computed(() => {
    const v = this.view();
    return v.kind === 'success' ? v.quote : null;
  });
  readonly errorMessage = computed(() => {
    const v = this.view();
    return v.kind === 'error' ? v.message : '';
  });
  /** Text for the always-present polite live region. Errors are announced by their own role="alert" block. */
  readonly announcement = computed(() => {
    const v = this.view();
    switch (v.kind) {
      case 'invalid':
        return 'This is not a valid quote link';
      case 'loading':
        return `Loading quote ${v.id}`;
      case 'success':
        return `Quote ${v.id} loaded`;
      case 'notFound':
        return `Quote ${v.id} is no longer available`;
      case 'error':
        return '';
    }
  });

  /** Repeats the request for the CURRENT id (read at call time). Used by Retry and by the list's Refresh. */
  reload(): void {
    this.retries.next();
  }

  focusHeading(): void {
    this.heading()?.nativeElement.focus();
  }

  protected onEscape(event: Event): void {
    event.stopPropagation();
    this.closed.emit();
  }
}

function describeError(e: unknown): string {
  return e instanceof ApiError ? e.message : 'The Quotes API could not be reached.';
}
