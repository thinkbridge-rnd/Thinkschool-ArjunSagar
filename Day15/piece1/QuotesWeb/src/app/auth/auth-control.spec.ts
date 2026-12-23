import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import axe from 'axe-core';
import { installDialogShim } from '../shared/dialog-shim';
import { AuthControl } from './auth-control';

const loginResponse = { access_token: 'tok', refresh_token: 'ref', expires_in: 900 };

function setup() {
  installDialogShim();
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(AuthControl);
  const http = TestBed.inject(HttpTestingController);
  const el = fixture.nativeElement as HTMLElement;
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === label,
    ) as HTMLButtonElement;
  const dialog = () => el.querySelector('dialog')!;
  const email = () => el.querySelector<HTMLInputElement>('#header-signin-email')!;
  const password = () => el.querySelector<HTMLInputElement>('#header-signin-password')!;
  const type = async (input: HTMLInputElement, value: string) => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  const openDialog = async () => {
    await fixture.whenStable();
    button('Sign in').click();
    await fixture.whenStable();
  };
  const signIn = async (mail = 'writer@example.test', pw = 'pw') => {
    await type(email(), mail);
    await type(password(), pw);
    el.querySelector('form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();
  };
  return { fixture, http, el, button, dialog, email, password, openDialog, signIn };
}

describe('AuthControl (header)', () => {
  it('signed out: a Sign in button; the modal is closed and renders no form', async () => {
    const { fixture, el, button, dialog } = setup();
    await fixture.whenStable();
    expect(button('Sign in').getAttribute('aria-haspopup')).toBe('dialog');
    expect(dialog().open).toBe(false);
    expect(el.querySelector('form')).toBeNull();
  });

  it('Sign in opens a labelled modal with the email focused', async () => {
    const { el, dialog, email, openDialog } = setup();
    await openDialog();
    expect(dialog().open).toBe(true);
    expect(el.querySelector(`#${dialog().getAttribute('aria-labelledby')}`)?.textContent).toBe(
      'Sign in',
    );
    expect(el.querySelector('label[for="header-signin-email"]')).not.toBeNull();
    expect(document.activeElement).toBe(email());
  });

  it('the dialog adds no second banner landmark (no <header> outside a sectioning element)', async () => {
    const { el, openDialog } = setup();
    await openDialog();
    expect(el.querySelector('dialog header')).toBeNull();
  });

  it('closing the dialog (Close button) returns focus to Sign in and discards what was typed', async () => {
    const { fixture, el, button, dialog, email, openDialog } = setup();
    await openDialog();
    email().value = 'someone@example.test';
    email().dispatchEvent(new Event('input'));

    el.querySelector<HTMLButtonElement>('button[aria-label="Close sign in"]')!.click();
    await fixture.whenStable();

    expect(dialog().open).toBe(false);
    expect(el.querySelector('form')).toBeNull();
    expect(document.activeElement).toBe(button('Sign in'));
  });

  it('a successful sign-in closes the dialog, shows the account and focuses it', async () => {
    const { fixture, http, el, dialog, openDialog, signIn } = setup();
    await openDialog();
    await signIn();
    http.expectOne('/api/auth/login').flush(loginResponse);
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    await fixture.whenStable();

    expect(dialog().open).toBe(false);
    const account = el.querySelector('.account')!;
    expect(account.textContent).toContain('writer@example.test');
    expect(document.activeElement).toBe(account);
  });

  it('a failed sign-in keeps the dialog open, clears the password and keeps the email', async () => {
    const { fixture, http, el, dialog, email, password, openDialog, signIn } = setup();
    await openDialog();
    await signIn('writer@example.test', 'wrong');
    http.expectOne('/api/auth/login').flush({}, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(dialog().open).toBe(true);
    expect(el.querySelector('#header-signin-login-error')?.textContent).toContain(
      'Invalid email or password.',
    );
    expect(password().value).toBe('');
    expect(email().value).toBe('writer@example.test');
    expect(document.activeElement).toBe(password());
  });

  it('Sign out returns to the Sign in button and focuses it', async () => {
    const { fixture, http, button, openDialog, signIn } = setup();
    await openDialog();
    await signIn();
    http.expectOne('/api/auth/login').flush(loginResponse);
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();

    button('Sign out').click();
    await fixture.whenStable();

    expect(document.activeElement).toBe(button('Sign in'));
  });

  it('has no axe violations signed out with the dialog open, and signed in', async () => {
    const { fixture, http, el, openDialog, signIn } = setup();
    const scan = async () =>
      (await axe.run(el, { rules: { 'color-contrast': { enabled: false } } })).violations.map(
        (v) => v.id,
      );
    await openDialog();
    expect(await scan()).toEqual([]);
    await signIn();
    http.expectOne('/api/auth/login').flush(loginResponse);
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(await scan()).toEqual([]);
  });
});
