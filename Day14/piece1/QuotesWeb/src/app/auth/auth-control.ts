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
import { AuthService } from './auth.service';
import { SignInForm } from './sign-in-form';

/**
 * Header authentication control. Signed out: a "Sign in" button that opens a modal <dialog> (showModal: top layer,
 * the rest of the page inert, Escape closes) containing the sign-in form. Signed in: the account and "Sign out".
 * Focus: opening moves it to the email field; closing returns it to "Sign in"; signing in moves it to the account
 * status; signing out moves it to "Sign in".
 */
@Component({
  selector: 'app-auth-control',
  imports: [SignInForm],
  templateUrl: './auth-control.html',
  styleUrl: './auth-control.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AuthControl {
  protected readonly auth = inject(AuthService);
  private readonly injector = inject(Injector);

  /** The form is rendered only while the dialog is open, so it always starts empty and never keeps a password. */
  protected readonly dialogOpen = signal(false);

  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly signInButton = viewChild<ElementRef<HTMLButtonElement>>('signInButton');
  private readonly account = viewChild<ElementRef<HTMLElement>>('account');
  private readonly form = viewChild(SignInForm);

  protected open(): void {
    this.dialogOpen.set(true);
    this.dialog().nativeElement.showModal();
    afterNextRender(() => this.form()?.focusEmail(), { injector: this.injector });
  }

  protected close(): void {
    this.dialog().nativeElement.close(); // fires (close) → onClosed()
  }

  /** Every way the dialog closes (Close button, Escape, successful sign-in) ends here. */
  protected onClosed(): void {
    this.dialogOpen.set(false);
    afterNextRender(
      () => (this.auth.isSignedIn() ? this.account() : this.signInButton())?.nativeElement.focus(),
      { injector: this.injector },
    );
  }

  protected signOut(): void {
    this.auth.signOut();
    afterNextRender(() => this.signInButton()?.nativeElement.focus(), { injector: this.injector });
  }
}
