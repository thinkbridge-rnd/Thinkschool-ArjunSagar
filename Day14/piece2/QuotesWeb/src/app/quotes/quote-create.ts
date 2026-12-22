import { HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  computed,
  inject,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FieldTree, FormField, ValidationError, form, submit } from '@angular/forms/signals';
import { AuthService } from '../auth/auth.service';
import { SignInForm } from '../auth/sign-in-form';
import { Quote } from './quote.model';
import { QuotesApiService } from './quotes-api.service';
import {
  AUTHOR_MAX_LENGTH,
  QuoteDraft,
  TEXT_MAX_LENGTH,
  dotnetTrim,
  quoteSchema,
} from './quote-validation';

type SubmitStatus = 'idle' | 'success' | 'error';
type FieldName = 'author' | 'text';
type ServerErrors = Partial<Record<FieldName, string[]>>;
type SubmissionErrors = ValidationError.WithOptionalFieldTree[];

interface FieldView {
  /** True when the field is invalid AND has been touched (blurred or a submit was attempted). */
  showErrors: boolean;
  messages: string[];
}

const EMPTY_DRAFT: QuoteDraft = { author: '', text: '' };

@Component({
  selector: 'app-quote-create',
  imports: [FormField, SignInForm],
  templateUrl: './quote-create.html',
  styleUrl: './quote-create.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteCreate {
  private readonly api = inject(QuotesApiService);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly auth = inject(AuthService);

  /** Emits the quote the API returned (201), so the host can refresh whatever shows quotes. */
  readonly created = output<Quote>();
  /** The "View created quote" action. */
  readonly viewQuote = output<number>();
  /** The panel's Close button; the host owns the dialog. */
  readonly closeRequested = output<void>();

  protected readonly authorMax = AUTHOR_MAX_LENGTH;
  protected readonly textMax = TEXT_MAX_LENGTH;

  /**
   * The draft is a plain signal and the form is a field tree over it: every value, touched, dirty and error state is
   * itself a signal, so the zoneless OnPush template re-renders from them with no event bridging.
   */
  private readonly draft = signal<QuoteDraft>({ ...EMPTY_DRAFT });
  readonly form = form(this.draft, quoteSchema, { name: 'quote' });

  readonly status = signal<SubmitStatus>('idle');
  /** Non-field failure of the last submit (401, 403, 5xx, network, unrecognised 400). */
  readonly submitError = signal<string | null>(null);
  readonly createdQuote = signal<Quote | null>(null);

  /** Shown when a submit was attempted while signed out, or when the session ended. */
  readonly signInNotice = signal<string | null>(null);

  /** Set by submit() for exactly as long as the request is in flight. */
  protected readonly submitting = computed(() => this.form().submitting());
  protected readonly authorView = computed(() => fieldView(this.form.author));
  protected readonly textView = computed(() => fieldView(this.form.text));
  protected readonly authorLength = computed(() => dotnetTrim(this.form.author().value()).length);
  protected readonly textLength = computed(() => dotnetTrim(this.form.text().value()).length);

  private readonly signInForm = viewChild(SignInForm);
  private readonly signedInStatus = viewChild<ElementRef<HTMLElement>>('signedInStatus');
  private readonly successHeading = viewChild<ElementRef<HTMLElement>>('successHeading');

  protected async onSubmit(event: Event): Promise<void> {
    event.preventDefault(); // no ReactiveFormsModule here, so nothing else stops the native submission
    if (this.submitting()) return; // duplicate Enter / double click while a request is pending

    // Every attempt, valid or not, starts without the previous attempt's outcome.
    this.submitError.set(null);
    this.status.set('idle');

    let focusFirstInvalid = false;
    await submit(this.form, {
      // Runs only when the form is valid; marks every field touched first either way.
      action: async () => {
        const errors = await this.send();
        focusFirstInvalid = errors.length > 0;
        return errors;
      },
      onInvalid: () => (focusFirstInvalid = true),
    });
    // submit() resolves only after it has attached the server's field errors, so the first invalid field is
    // determined, and focused, with those errors in place.
    if (focusFirstInvalid) this.focusFirstInvalid();
  }

  /** Opening the panel: the first thing to fill in (the sign-in email when signed out, otherwise the author). */
  focusFirstField(): void {
    if (this.auth.isSignedIn()) this.form.author().focusBoundControl();
    else this.signInForm()?.focusEmail();
  }

  /** Re-opening the panel starts from a clean outcome; entered values and server errors are kept. */
  clearOutcome(): void {
    if (this.status() === 'success') this.status.set('idle');
  }

  protected onSignedIn(): void {
    this.signInNotice.set(null);
    this.focusAfterRender(() => this.signedInStatus());
  }

  protected signOut(): void {
    this.auth.signOut();
    this.signInNotice.set(null);
    this.focusSignInAfterRender(); // the Sign out button is about to disappear
  }

  protected viewCreated(): void {
    const quote = this.createdQuote();
    if (quote) this.viewQuote.emit(quote.id);
  }

  /**
   * The submit action. Resolves with the server's field errors (400), or with none. The request is an Observable
   * unsubscribed when the component is destroyed, which cancels it; completion then resolves the promise with no
   * errors, so submit() still ends its submitting state.
   */
  private send(): Promise<SubmissionErrors> {
    const token = this.auth.accessToken();
    if (token === null) {
      this.signInNotice.set('Sign in to add your quote. What you have typed is kept.');
      this.focusSignInAfterRender();
      return Promise.resolve([]);
    }

    // The payload is a snapshot taken now, normalised exactly as the API will normalise it.
    const { author, text } = this.form().value();
    return new Promise((resolve) => {
      this.api
        .createQuote({ author: dotnetTrim(author), text: dotnetTrim(text) }, token)
        .pipe(takeUntilDestroyed(this.destroyRef))
        .subscribe({
          next: (quote) => {
            this.onCreated(quote);
            resolve([]);
          },
          error: (e: unknown) => resolve(this.onFailure(e, token)),
          complete: () => resolve([]),
        });
    });
  }

  private onCreated(quote: Quote): void {
    this.form().reset({ ...EMPTY_DRAFT }); // empty, pristine, untouched: no stale errors on the next quote
    this.createdQuote.set(quote);
    this.status.set('success');
    this.created.emit(quote);
    afterNextRender(
      () => {
        this.successHeading()?.nativeElement.focus();
        // Moving focus to the message blurs the field the user submitted from (Enter), and a blur marks the field
        // touched, which would show "Author is required." on the new, empty draft. Reset the interaction state again
        // once focus has left the field; the values are already empty.
        this.form().reset();
      },
      { injector: this.injector },
    );
  }

  /** `token` is the access token the failed request was sent with. */
  private onFailure(e: unknown, token: string): SubmissionErrors {
    this.status.set('error');

    if (!(e instanceof HttpErrorResponse) || e.status === 0) {
      this.submitError.set('The Quotes API could not be reached. Your quote is kept; try again.');
      return [];
    }

    if (e.status === 400) {
      const errors = parseValidationErrors(e.error);
      if (Object.keys(errors).length > 0) {
        this.submitError.set(
          'The server rejected some entries. Fix the highlighted fields and try again.',
        );
        // Attached by submit() next to the field's own validation errors; Signal Forms drops a field's submission
        // errors as soon as that field's value changes.
        return [
          ...serverErrors(this.form.author, errors.author),
          ...serverErrors(this.form.text, errors.text),
        ];
      }
      this.submitError.set('The server could not read the quote (HTTP 400). Your quote is kept.');
      return [];
    }

    if (e.status === 401) {
      if (this.auth.accessToken() !== token) {
        // The rejected token is no longer the session's: the user signed out (and possibly in again) while the
        // request was pending. Ending the current session would sign out someone the server never rejected.
        this.submitError.set(
          'Your quote was not added because you signed out while it was being sent. Your quote is kept; try again.',
        );
        return [];
      }
      this.auth.signOut();
      this.status.set('idle');
      this.signInNotice.set('Your session has ended. Sign in again; your quote is kept.');
      this.focusSignInAfterRender();
      return [];
    }

    if (e.status === 403) {
      this.submitError.set('Your account does not have permission to add quotes.');
      return [];
    }

    this.submitError.set(
      `The Quotes API responded with an error (HTTP ${e.status}). Your quote is kept; try again.`,
    );
    return [];
  }

  private focusFirstInvalid(): void {
    const first = [this.form.author, this.form.text].find((field) => field().invalid());
    // After the render, so aria-invalid and aria-describedby are already on the field when focus lands.
    afterNextRender(() => first?.().focusBoundControl(), { injector: this.injector });
  }

  private focusSignInAfterRender(): void {
    afterNextRender(() => this.signInForm()?.focusEmail(), { injector: this.injector });
  }

  /** The target is looked up after the render, because the element may only exist once this change has been rendered. */
  private focusAfterRender(target: () => ElementRef<HTMLElement> | undefined): void {
    afterNextRender(() => target()?.nativeElement.focus(), { injector: this.injector });
  }
}

/** The field's messages: its own validation errors first, then the server's, without repeating a message. */
function fieldView(field: FieldTree<string>): FieldView {
  const state = field();
  const messages = [...new Set(state.errors().map((e) => e.message ?? ''))].filter((m) => m !== '');
  return { showErrors: state.invalid() && state.touched() && messages.length > 0, messages };
}

function serverErrors(field: FieldTree<string>, messages: string[] = []): SubmissionErrors {
  return messages.map((message) => ({ kind: 'server', message, fieldTree: field }));
}

/** Reads `errors` of an ASP.NET validation problem (`{ errors: { author: [..], text: [..] } }`) without trusting its shape. */
function parseValidationErrors(body: unknown): ServerErrors {
  const result: ServerErrors = {};
  if (typeof body !== 'object' || body === null || !('errors' in body)) return result;
  const errors = (body as { errors: unknown }).errors;
  if (typeof errors !== 'object' || errors === null) return result;

  for (const [key, value] of Object.entries(errors)) {
    const name = key.toLowerCase();
    if ((name === 'author' || name === 'text') && Array.isArray(value)) {
      const messages = value.filter((m): m is string => typeof m === 'string');
      if (messages.length > 0) result[name] = messages;
    }
  }
  return result;
}
