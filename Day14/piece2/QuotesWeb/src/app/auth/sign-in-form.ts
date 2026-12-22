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
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { dotnetTrim, requiredTrimmed } from '../quotes/quote-validation';
import { watchForm } from '../shared/watch-form';
import { AuthService } from './auth.service';

/**
 * The internal-JWT sign-in form, used inside the Add-quote panel and inside the header's Sign-in dialog. Element ids are
 * derived from `idPrefix`, so two instances never share an id (labels resolve to the first element with an id).
 */
@Component({
  selector: 'app-sign-in-form',
  imports: [ReactiveFormsModule],
  templateUrl: './sign-in-form.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SignInForm {
  private readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  readonly idPrefix = input('signin');
  /** Visible heading; null when the surrounding dialog already provides the title. */
  readonly heading = input<string | null>('Sign in to add quotes');
  /** Context message from the host (e.g. "Your session has ended"); announced and linked to the email field. */
  readonly notice = input<string | null>(null);
  /** Primary in the header dialog; secondary inside the Add-quote panel, where "Add quote" is the main action. */
  readonly primary = input(true);
  readonly signedIn = output<void>();

  readonly loginForm = this.fb.group({
    email: ['', requiredTrimmed],
    password: ['', Validators.required],
  });

  private readonly version = signal(0);
  readonly pending = signal(false);
  readonly loginError = signal<string | null>(null);

  protected readonly ids = computed(() => {
    const p = this.idPrefix();
    return {
      heading: `${p}-heading`,
      notice: `${p}-notice`,
      email: `${p}-email`,
      emailError: `${p}-email-error`,
      password: `${p}-password`,
      passwordError: `${p}-password-error`,
      loginError: `${p}-login-error`,
    };
  });
  protected readonly emailError = computed(() => {
    this.version();
    const c = this.loginForm.controls.email;
    return c.invalid && c.touched ? 'Email is required.' : null;
  });
  protected readonly passwordError = computed(() => {
    this.version();
    const c = this.loginForm.controls.password;
    return c.invalid && c.touched ? 'Password is required.' : null;
  });

  private readonly emailInput = viewChild<ElementRef<HTMLInputElement>>('emailInput');
  private readonly passwordInput = viewChild<ElementRef<HTMLInputElement>>('passwordInput');

  constructor() {
    watchForm(this.loginForm, () => this.version.update((v) => v + 1), this.destroyRef);
  }

  focusEmail(): void {
    this.emailInput()?.nativeElement.focus();
  }

  protected submit(): void {
    if (this.pending()) return;

    this.loginError.set(null);
    this.loginForm.markAllAsTouched();

    if (this.loginForm.invalid) {
      this.focusAfterRender(() =>
        this.loginForm.controls.email.invalid ? this.emailInput() : this.passwordInput(),
      );
      return;
    }

    const { email, password } = this.loginForm.getRawValue();
    this.pending.set(true);
    this.auth
      .login(dotnetTrim(email), password)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.pending.set(false);
          this.loginForm.reset(); // the password never outlives the request that used it
          this.signedIn.emit();
        },
        error: (e: unknown) => {
          this.pending.set(false);
          this.loginForm.controls.password.reset(); // keep the email, drop the password
          this.loginError.set(describeLoginError(e));
          this.focusAfterRender(() => this.passwordInput());
        },
      });
  }

  private focusAfterRender(target: () => ElementRef<HTMLElement> | undefined): void {
    afterNextRender(() => target()?.nativeElement.focus(), { injector: this.injector });
  }
}

function describeLoginError(e: unknown): string {
  if (e instanceof HttpErrorResponse) {
    if (e.status === 401) return 'Invalid email or password.';
    if (e.status === 400) return 'Enter your email and password.';
    if (e.status > 0) return `Sign-in failed (HTTP ${e.status}). Try again.`;
  }
  return 'The Quotes API could not be reached. Try again.';
}
