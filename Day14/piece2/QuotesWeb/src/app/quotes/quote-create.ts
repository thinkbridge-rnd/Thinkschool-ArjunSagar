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
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { AuthService } from '../auth/auth.service';
import { SignInForm } from '../auth/sign-in-form';
import { watchForm } from '../shared/watch-form';
import { Quote } from './quote.model';
import { QuotesApiService } from './quotes-api.service';
import {
  AUTHOR_MAX_LENGTH,
  TEXT_MAX_LENGTH,
  dotnetTrim,
  maxTrimmedLength,
  requiredTrimmed,
} from './quote-validation';

type SubmitStatus = 'idle' | 'submitting' | 'success' | 'error';
type FieldName = 'author' | 'text';
type ServerErrors = Partial<Record<FieldName, string[]>>;

interface FieldView {
  /** True when the field is invalid AND has been touched (blurred or a submit was attempted). */
  showErrors: boolean;
  messages: string[];
}

const FIELD_LABEL: Record<FieldName, string> = { author: 'Author', text: 'Text' };
const FIELD_MAX: Record<FieldName, number> = { author: AUTHOR_MAX_LENGTH, text: TEXT_MAX_LENGTH };

@Component({
  selector: 'app-quote-create',
  imports: [ReactiveFormsModule, SignInForm],
  templateUrl: './quote-create.html',
  styleUrl: './quote-create.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteCreate {
  private readonly api = inject(QuotesApiService);
  private readonly fb = inject(NonNullableFormBuilder);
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

  readonly form = this.fb.group({
    author: ['', [requiredTrimmed, maxTrimmedLength(AUTHOR_MAX_LENGTH)]],
    text: ['', [requiredTrimmed, maxTrimmedLength(TEXT_MAX_LENGTH)]],
  });

  // Reactive Forms state is not signal-based, so the form bumps a version signal on every control event (value,
  // status, touched, pristine, reset) and every computed below reads it. That is what makes the zoneless OnPush
  // template re-render when a control changes; no markForCheck / detectChanges is involved. See watchForm().
  private readonly formVersion = signal(0);

  readonly status = signal<SubmitStatus>('idle');
  /** Non-field failure of the last submit (401, 403, 5xx, network, unrecognised 400). */
  readonly submitError = signal<string | null>(null);
  readonly serverErrors = signal<ServerErrors>({});
  readonly createdQuote = signal<Quote | null>(null);

  /** Shown when a submit was attempted while signed out, or when the session ended. */
  readonly signInNotice = signal<string | null>(null);

  protected readonly submitting = computed(() => this.status() === 'submitting');
  protected readonly authorView = computed(() => this.fieldView('author'));
  protected readonly textView = computed(() => this.fieldView('text'));
  protected readonly authorLength = computed(
    () => (this.formVersion(), dotnetTrim(this.form.controls.author.value).length),
  );
  protected readonly textLength = computed(
    () => (this.formVersion(), dotnetTrim(this.form.controls.text.value).length),
  );

  private readonly authorInput = viewChild<ElementRef<HTMLInputElement>>('authorInput');
  private readonly textInput = viewChild<ElementRef<HTMLTextAreaElement>>('textInput');
  private readonly signInForm = viewChild(SignInForm);
  private readonly signedInStatus = viewChild<ElementRef<HTMLElement>>('signedInStatus');
  private readonly successHeading = viewChild<ElementRef<HTMLElement>>('successHeading');

  constructor() {
    watchForm(this.form, () => this.formVersion.update((v) => v + 1), this.destroyRef);

    // Editing a field clears the server's complaint about that field only. Angular has already re-run the
    // validators (dropping the `server` error key) by the time valueChanges emits.
    for (const name of ['author', 'text'] as const) {
      this.form.controls[name].valueChanges
        .pipe(takeUntilDestroyed())
        .subscribe(() => this.clearServerError(name));
    }
  }

  protected submit(): void {
    if (this.submitting()) return; // duplicate Enter / double click while a request is pending

    this.submitError.set(null);
    this.form.markAllAsTouched();

    if (this.form.invalid) {
      this.status.set('idle');
      this.focusFirstInvalid();
      return;
    }

    const token = this.auth.accessToken();
    if (token === null) {
      this.status.set('idle');
      this.signInNotice.set('Sign in to add your quote. What you have typed is kept.');
      this.focusSignInAfterRender();
      return;
    }

    // The payload is a snapshot taken now, normalised exactly as the API will normalise it.
    const { author, text } = this.form.getRawValue();
    this.status.set('submitting');
    this.api
      .createQuote({ author: dotnetTrim(author), text: dotnetTrim(text) }, token)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (quote) => this.onCreated(quote),
        error: (e: unknown) => this.onFailure(e),
      });
  }

  /** Opening the panel: the first thing to fill in (the sign-in email when signed out, otherwise the author). */
  focusFirstField(): void {
    if (this.auth.isSignedIn()) this.authorInput()?.nativeElement.focus();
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

  private onCreated(quote: Quote): void {
    this.form.reset(); // empty, pristine, untouched: no stale errors on the next quote
    this.serverErrors.set({});
    this.createdQuote.set(quote);
    this.status.set('success');
    this.created.emit(quote);
    this.focusAfterRender(() => this.successHeading());
  }

  private onFailure(e: unknown): void {
    this.status.set('error');

    if (!(e instanceof HttpErrorResponse) || e.status === 0) {
      this.submitError.set('The Quotes API could not be reached. Your quote is kept; try again.');
      return;
    }

    if (e.status === 400) {
      const errors = parseValidationErrors(e.error);
      if (Object.keys(errors).length > 0) {
        this.applyServerErrors(errors);
        this.submitError.set(
          'The server rejected some entries. Fix the highlighted fields and try again.',
        );
        this.focusFirstInvalid();
        return;
      }
      this.submitError.set('The server could not read the quote (HTTP 400). Your quote is kept.');
      return;
    }

    if (e.status === 401) {
      this.auth.signOut();
      this.status.set('idle');
      this.signInNotice.set('Your session has ended. Sign in again; your quote is kept.');
      this.focusSignInAfterRender();
      return;
    }

    if (e.status === 403) {
      this.submitError.set('Your account does not have permission to add quotes.');
      return;
    }

    this.submitError.set(
      `The Quotes API responded with an error (HTTP ${e.status}). Your quote is kept; try again.`,
    );
  }

  /** Adds the server's messages WITHOUT replacing the client-side errors already on the control. */
  private applyServerErrors(errors: ServerErrors): void {
    this.serverErrors.set(errors);
    for (const name of ['author', 'text'] as const) {
      if (errors[name]?.length) {
        const control = this.form.controls[name];
        control.setErrors({ ...control.errors, server: true });
        control.markAsTouched();
      }
    }
  }

  private clearServerError(name: FieldName): void {
    if (this.serverErrors()[name] === undefined) return;
    this.serverErrors.update((current) => ({ ...current, [name]: undefined }));
  }

  private fieldView(name: FieldName): FieldView {
    this.formVersion();
    const server = this.serverErrors()[name] ?? [];
    const control = this.form.controls[name];
    const label = FIELD_LABEL[name];
    const messages: string[] = [];

    if (control.hasError('required')) messages.push(`${label} is required.`);
    if (control.hasError('maxlength'))
      messages.push(`${label} must be at most ${FIELD_MAX[name]} characters.`);
    for (const message of server) if (!messages.includes(message)) messages.push(message);

    return { showErrors: control.invalid && control.touched && messages.length > 0, messages };
  }

  private focusFirstInvalid(): void {
    const first = (['author', 'text'] as const).find((n) => this.form.controls[n].invalid);
    this.focusAfterRender(() =>
      first === 'author' ? this.authorInput() : first === 'text' ? this.textInput() : undefined,
    );
  }

  private focusSignInAfterRender(): void {
    afterNextRender(() => this.signInForm()?.focusEmail(), { injector: this.injector });
  }

  /** The target is looked up after the render, because the element may only exist once this change has been rendered. */
  private focusAfterRender(target: () => ElementRef<HTMLElement> | undefined): void {
    afterNextRender(() => target()?.nativeElement.focus(), { injector: this.injector });
  }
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
