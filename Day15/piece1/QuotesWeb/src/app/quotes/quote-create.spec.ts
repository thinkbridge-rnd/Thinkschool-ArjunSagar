import {
  HttpTestingController,
  TestRequest,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import axe from 'axe-core';
import { Quote } from './quote.model';
import { QuoteCreate } from './quote-create';
import { AuthService } from '../auth/auth.service';
import { provideApiHttp } from '../http/provide-api-http';

/*
 * These tests drive the component only through the DOM (input / blur / click / submit events) and wait with
 * fixture.whenStable(). None calls fixture.detectChanges(), so a control change that failed to schedule a render under
 * zoneless OnPush would leave the DOM stale and fail the assertion.
 */

const created: Quote = { id: 31, author: 'Ada Lovelace', text: 'Hello.' };
const loginResponse = { access_token: 'tok-abc', refresh_token: 'refresh-xyz', expires_in: 900 };
const noContent = { status: 204, statusText: 'No Content' };

function setup() {
  TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(QuoteCreate);
  const http = TestBed.inject(HttpTestingController);
  const el = fixture.nativeElement as HTMLElement;
  const cmp = fixture.componentInstance;

  const q = <T extends HTMLElement>(selector: string) => el.querySelector<T>(selector)!;
  const author = () => q<HTMLInputElement>('#quote-author');
  const text = () => q<HTMLTextAreaElement>('#quote-text');
  const email = () => q<HTMLInputElement>('#signin-email');
  const password = () => q<HTMLInputElement>('#signin-password');
  const addButton = () => q<HTMLButtonElement>('.quote-form button[type="submit"]');
  const content = () => el.textContent ?? '';
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find(
      (b) => b.textContent?.trim() === label,
    ) as HTMLButtonElement;

  const type = async (input: HTMLInputElement | HTMLTextAreaElement, value: string) => {
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  const blur = async (input: HTMLElement) => {
    input.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
  };
  const submitQuote = async () => {
    q<HTMLFormElement>('.quote-form').dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();
  };
  const signInForm = () => q<HTMLFormElement>('.signin');
  const signIn = async (mail = 'writer@example.test', pw = 'throwaway-pw') => {
    await type(email(), mail);
    await type(password(), pw);
    signInForm().dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();
  };
  /** Signs in through the real form and answers both requests (login, then the refresh-token revoke). */
  const signedIn = async () => {
    await fixture.whenStable();
    await signIn();
    http.expectOne('/api/auth/login').flush(loginResponse);
    http.expectOne('/api/auth/logout').flush(null, noContent);
    await fixture.whenStable();
  };
  const fill = async (a: string, t: string) => {
    await type(author(), a);
    await type(text(), t);
  };
  const post = (): TestRequest => http.expectOne('/api/quotes');

  return {
    fixture,
    http,
    el,
    cmp,
    q,
    author,
    text,
    email,
    password,
    addButton,
    content,
    button,
    type,
    blur,
    submitQuote,
    signIn,
    signedIn,
    fill,
    post,
    signInForm,
  };
}

describe('QuoteCreate — structure and empty state', () => {
  it('starts empty with associated labels, counters and no errors', async () => {
    const { fixture, el, author, text } = setup();
    await fixture.whenStable();

    expect(el.querySelector('label[for="quote-author"]')?.textContent).toContain('Author');
    expect(el.querySelector('label[for="quote-text"]')?.textContent).toContain('Quote');
    expect(author().value).toBe('');
    expect(text().value).toBe('');
    expect(author().hasAttribute('aria-invalid')).toBe(false);
    expect(author().getAttribute('aria-describedby')).toBe('quote-author-hint');
    expect(el.querySelector('#quote-author-hint')?.textContent).toContain('0 / 200');
    expect(el.querySelector('#quote-text-hint')?.textContent).toContain('0 / 1000');
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
    // Native required semantics for assistive technology; novalidate keeps the browser's own bubbles out.
    expect(author().required).toBe(true);
    expect(text().required).toBe(true);
    expect(el.querySelector('.quote-form')?.hasAttribute('novalidate')).toBe(true);
  });

  it('names the sign-in and quote forms as landmarks', async () => {
    const { fixture, el } = setup();
    await fixture.whenStable();
    expect(el.querySelector('form[aria-label="New quote"]')).not.toBeNull();
    expect(el.querySelector('form[aria-labelledby="signin-heading"]')).not.toBeNull();
  });
});

describe('QuoteCreate — validation and focus (zoneless, no forced change detection)', () => {
  it('invalid submit sends nothing, shows both errors, wires aria and focuses the first invalid field', async () => {
    const { http, fixture, el, author, text, submitQuote } = setup();
    await fixture.whenStable();

    await submitQuote();
    await fixture.whenStable();

    http.expectNone('/api/quotes');
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe(
      'Author is required.',
    ); // once
    expect(el.querySelector('#quote-text-error')?.textContent?.trim()).toBe('Text is required.');
    expect(author().getAttribute('aria-invalid')).toBe('true');
    expect(text().getAttribute('aria-invalid')).toBe('true');
    expect(author().getAttribute('aria-describedby')).toBe('quote-author-hint quote-author-error');
    expect(document.activeElement).toBe(author());
  });

  it('focuses the text field when only the text is invalid', async () => {
    const { type, author, text, submitQuote, fixture, http } = setup();
    await fixture.whenStable();
    await type(author(), 'Ada');

    await submitQuote();
    await fixture.whenStable();

    expect(document.activeElement).toBe(text());
    expect(author().hasAttribute('aria-invalid')).toBe(false);
    http.expectNone('/api/quotes');
  });

  it('re-focuses the first invalid field on a repeated invalid submit', async () => {
    const { author, text, submitQuote, fixture } = setup();
    await fixture.whenStable();
    await submitQuote();
    await fixture.whenStable();
    text().focus();
    expect(document.activeElement).toBe(text());

    await submitQuote();
    await fixture.whenStable();

    expect(document.activeElement).toBe(author());
  });

  it('shows an error after blur, and clears it as soon as the value becomes valid', async () => {
    const { fixture, el, author, type, blur } = setup();
    await fixture.whenStable();
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');

    await blur(author()); // touched but empty
    expect(el.querySelector('#quote-author-error')?.textContent).toContain('Author is required.');
    expect(author().getAttribute('aria-invalid')).toBe('true');

    await type(author(), 'Ada');
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
    expect(author().hasAttribute('aria-invalid')).toBe(false);
    expect(author().getAttribute('aria-describedby')).toBe('quote-author-hint');
  });

  it('tracks pristine → dirty → touched per field, and reset after a successful submit returns to pristine and untouched', async () => {
    const { fixture, cmp, author, text, type, blur, signedIn, submitQuote, post } = setup();
    await signedIn();
    const state = () => ({
      dirty: cmp.form.author().dirty(),
      touched: cmp.form.author().touched(),
      textDirty: cmp.form.text().dirty(),
    });
    expect(state()).toEqual({ dirty: false, touched: false, textDirty: false });

    await type(author(), 'Ada');
    expect(state()).toEqual({ dirty: true, touched: false, textDirty: false });
    await blur(author());
    expect(state()).toEqual({ dirty: true, touched: true, textDirty: false });

    await type(text(), 'Hello');
    await submitQuote();
    post().flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(state()).toEqual({ dirty: false, touched: false, textDirty: false });
    expect(cmp.form().value()).toEqual({ author: '', text: '' });
    expect(cmp.form.text().touched()).toBe(false); // submit had marked it touched
  });

  it('shows the error of a second field touched after the first one (group touched-state does not re-emit)', async () => {
    const { fixture, el, author, text, blur } = setup();
    await fixture.whenStable();

    await blur(author());
    expect(el.querySelector('#quote-text-error')?.textContent?.trim()).toBe('');
    await blur(text());

    expect(el.querySelector('#quote-text-error')?.textContent).toContain('Text is required.');
    expect(text().getAttribute('aria-invalid')).toBe('true');
  });

  it('does not show errors for an untouched field while the user is still typing', async () => {
    const { fixture, el, type, author } = setup();
    await fixture.whenStable();
    await type(author(), 'a'.repeat(201)); // invalid, never blurred
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
  });

  it('treats whitespace-only values (including U+0085) as missing', async () => {
    const { fixture, el, fill, blur, author, text, http, submitQuote } = setup();
    await fixture.whenStable();
    await fill('   \t', '\u0085\u3000');
    await blur(author());
    await blur(text());
    await submitQuote();
    await fixture.whenStable();

    expect(el.querySelector('#quote-author-error')?.textContent).toContain('Author is required.');
    expect(el.querySelector('#quote-text-error')?.textContent).toContain('Text is required.');
    http.expectNone('/api/quotes');
  });

  it('enforces 200 / 201 for the author and 1000 / 1001 for the text, counting the trimmed value', async () => {
    const { fixture, el, fill, blur, author, text } = setup();
    await fixture.whenStable();

    await fill('a'.repeat(201), 'b'.repeat(1001));
    await blur(author());
    await blur(text());
    expect(el.querySelector('#quote-author-error')?.textContent).toContain(
      'Author must be at most 200 characters.',
    );
    expect(el.querySelector('#quote-text-error')?.textContent).toContain(
      'Text must be at most 1000 characters.',
    );
    expect(el.querySelector('#quote-author-hint')?.textContent).toContain('201 / 200');

    await fill(`  ${'a'.repeat(200)}\u0085 `, `\n${'b'.repeat(1000)}\u3000`);
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
    expect(el.querySelector('#quote-text-error')?.textContent?.trim()).toBe('');
    expect(el.querySelector('#quote-author-hint')?.textContent).toContain('200 / 200');
  });

  it('does not use the maxlength attribute, which would count untrimmed text and stop typing', async () => {
    const { fixture, author, text } = setup();
    await fixture.whenStable();
    expect(author().hasAttribute('maxlength')).toBe(false);
    expect(text().hasAttribute('maxlength')).toBe(false);
  });
});

describe('QuoteCreate — authentication', () => {
  it('submitting a valid quote while signed out sends nothing, shows the sign-in notice and focuses the email field', async () => {
    const { fixture, el, fill, submitQuote, http, email, author, text } = setup();
    await fixture.whenStable();
    await fill('Ada', 'Hello');

    await submitQuote();
    await fixture.whenStable();

    http.expectNone('/api/quotes');
    expect(el.querySelector('#signin-notice')?.textContent).toContain('Sign in to add your quote');
    expect(document.activeElement).toBe(email());
    expect(email().getAttribute('aria-describedby')).toBe('signin-notice');
    expect(author().value).toBe('Ada');
    expect(text().value).toBe('Hello');
  });

  it('signs in with the typed credentials, clears the password field and moves focus to the signed-in status', async () => {
    const { fixture, http, el, type, email, password, signInForm, content } = setup();
    await fixture.whenStable();
    await type(email(), '  writer@example.test ');
    await type(password(), 'throwaway-pw');

    signInForm().dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();

    const login = http.expectOne('/api/auth/login');
    expect(login.request.body).toEqual({ email: 'writer@example.test', password: 'throwaway-pw' });
    login.flush(loginResponse);
    http.expectOne('/api/auth/logout').flush(null, noContent);
    await fixture.whenStable();

    expect(content()).toContain('Signed in as');
    expect(content()).toContain('writer@example.test');
    expect(el.querySelector('.signin')).toBeNull();
    expect(document.activeElement).toBe(el.querySelector('.signed-in'));
    expect(content()).not.toContain('throwaway-pw');
  });

  it('shows a generic message for wrong credentials, empties the password, keeps the email and focuses the password', async () => {
    const { fixture, http, el, signIn, email, password } = setup();
    await fixture.whenStable();
    await signIn('writer@example.test', 'wrong');
    http
      .expectOne('/api/auth/login')
      .flush({ title: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(el.querySelector('#signin-login-error')?.textContent).toContain(
      'Invalid email or password.',
    );
    expect(password().value).toBe('');
    expect(email().value).toBe('writer@example.test');
    expect(password().getAttribute('aria-invalid')).toBe('true');
    expect(password().getAttribute('aria-describedby')).toBe('signin-login-error');
    expect(document.activeElement).toBe(password());
  });

  it('validates the sign-in fields without sending a request', async () => {
    const { fixture, http, el, signInForm, email } = setup();
    await fixture.whenStable();
    signInForm().dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();

    http.expectNone('/api/auth/login');
    expect(el.querySelector('#signin-email-error')?.textContent).toContain('Email is required.');
    expect(el.querySelector('#signin-password-error')?.textContent).toContain(
      'Password is required.',
    );
    expect(document.activeElement).toBe(email());
  });

  it('prevents a duplicate sign-in request while one is pending and makes the fields read-only', async () => {
    const { fixture, http, el, signIn, signInForm, email, password } = setup();
    await fixture.whenStable();
    await signIn();

    signInForm().dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();

    expect(email().readOnly).toBe(true);
    expect(password().readOnly).toBe(true);
    expect(el.querySelector('.signin button[type="submit"]')?.getAttribute('aria-disabled')).toBe(
      'true',
    );
    http.expectOne('/api/auth/login').flush(loginResponse); // exactly one
    http.expectOne('/api/auth/logout').flush(null, noContent);
  });

  it('Sign out clears the session, empties the sign-in fields and moves focus to the email field', async () => {
    const { fixture, signedIn, button, email, password, content } = setup();
    await signedIn();

    button('Sign out').click();
    await fixture.whenStable();

    expect(content()).not.toContain('Signed in as');
    expect(email().value).toBe('');
    expect(password().value).toBe('');
    expect(document.activeElement).toBe(email());
  });
});

describe('QuoteCreate — submission', () => {
  it('POSTs the trimmed values with the bearer token, then resets, announces and offers View created quote', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author, text, content, cmp, button } =
      setup();
    await signedIn();
    await fill('  Ada Lovelace \u0085', '\tHello.\u3000');
    const emitted: Quote[] = [];
    cmp.created.subscribe((qt) => emitted.push(qt));
    const viewed: number[] = [];
    cmp.viewQuote.subscribe((id) => viewed.push(id));

    await submitQuote();
    const req = post();
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ author: 'Ada Lovelace', text: 'Hello.' });
    expect(req.request.headers.get('Authorization')).toBe('Bearer tok-abc');
    req.flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(emitted).toEqual([created]);
    expect(author().value).toBe('');
    expect(text().value).toBe('');
    expect(author().hasAttribute('aria-invalid')).toBe(false);
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
    expect(el.querySelector('.success[role="status"]')?.textContent).toContain('#31');
    expect(content()).toContain('Ada Lovelace was added');
    expect(document.activeElement).toBe(el.querySelector('.success p'));

    button('View created quote').click();
    expect(viewed).toEqual([31]);
  });

  it('after a success submitted with Enter from a field, the reset form shows no error when focus leaves that field', async () => {
    // Found in the real browser (and present in the Day 14 Task 1 version too): focus moving from the field to the
    // success message blurred the freshly reset, empty field, which marked it touched and showed "Author is required.".
    const { fixture, el, signedIn, fill, submitQuote, post, author, cmp } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    author().focus(); // Enter pressed in the Author field submits the form
    await submitQuote();
    post().flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(document.activeElement).toBe(el.querySelector('.success p'));
    expect(cmp.form.author().touched()).toBe(false);
    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
    expect(author().hasAttribute('aria-invalid')).toBe(false);
  });

  it('shows the submitting state, blocks duplicate submits and keeps focus where it was', async () => {
    const { fixture, http, el, signedIn, fill, submitQuote, post, author, text, addButton, cmp } =
      setup();
    await signedIn();
    await fill('Ada', 'Hello');
    addButton().focus();

    await submitQuote();

    expect(addButton().textContent?.trim()).toBe('Adding…');
    expect(addButton().getAttribute('aria-disabled')).toBe('true');
    expect(addButton().disabled).toBe(false); // aria-disabled, not disabled: the button keeps focus
    expect(document.activeElement).toBe(addButton());

    addButton().click(); // second click
    await submitQuote(); // Enter-style second submit
    await fixture.whenStable();
    const req = post(); // expectOne fails if a second request was sent
    http.expectNone('/api/quotes');

    expect(author().readOnly).toBe(true);
    expect(text().readOnly).toBe(true);
    expect(author().getAttribute('aria-readonly')).toBe('true');
    expect(author().disabled).toBe(false);
    // Read-only is an explicit binding, not a Signal Forms readonly() rule: a readonly() field skips validation and
    // reports itself untouched while read-only. Validation and field state must stay live during the request.
    expect(cmp.form.author().touched()).toBe(true);
    cmp.form.author().value.set(' ');
    expect(
      cmp.form
        .author()
        .errors()
        .map((e) => e.kind),
    ).toEqual(['required']);
    cmp.form.author().value.set('Ada');

    req.flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(addButton().textContent?.trim()).toBe('Add quote');
    expect(addButton().hasAttribute('aria-disabled')).toBe(false);
    expect(author().readOnly).toBe(false);
    expect(el.querySelector('.success')).not.toBeNull();
  });

  it('what the user types is ignored while pending: the payload is the snapshot taken at submit', async () => {
    const { fixture, signedIn, fill, submitQuote, post, cmp } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();

    // The fields are read-only in the UI; a programmatic change to the model must not alter the request already sent.
    cmp.form.author().value.set('Changed');
    const req = post();
    expect(req.request.body).toEqual({ author: 'Ada', text: 'Hello' });
    req.flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
  });

  it.each([
    [500, 'HTTP 500'],
    [503, 'HTTP 503'],
  ])('keeps the entered values and allows a retry after HTTP %i', async (status, label) => {
    const { fixture, el, signedIn, fill, submitQuote, post, author, text, content, addButton } =
      setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush('boom', { status, statusText: 'Server Error' });
    await fixture.whenStable();

    expect(el.querySelector('.form-error[role="alert"]')?.textContent).toContain(label);
    expect(author().value).toBe('Ada');
    expect(text().value).toBe('Hello');
    expect(addButton().hasAttribute('aria-disabled')).toBe(false);
    expect(content()).not.toContain('was added');

    await submitQuote();
    post().flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(content()).toContain('was added');
  });

  it('a new attempt clears the previous outcome even when it is invalid (error message, then success message)', async () => {
    const { fixture, el, signedIn, fill, type, submitQuote, post, author } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush('boom', { status: 500, statusText: 'Server Error' });
    await fixture.whenStable();
    expect(el.querySelector('.form-error')).not.toBeNull();

    await type(author(), '  ');
    await submitQuote(); // invalid: nothing is sent, but the stale HTTP 500 message goes
    await fixture.whenStable();
    expect(el.querySelector('.form-error')).toBeNull();

    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(el.querySelector('.success')).not.toBeNull();

    await submitQuote(); // the reset form is empty, so invalid: the success message goes
    await fixture.whenStable();
    expect(el.querySelector('.success')).toBeNull();
  });

  it('cancels the in-flight request when the component is destroyed', async () => {
    const { fixture, signedIn, fill, submitQuote, post, cmp } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    const req = post();

    fixture.destroy();

    expect(req.cancelled).toBe(true); // unsubscribed, not merely ignored
    await new Promise((resolve) => setTimeout(resolve)); // submit() settles its promise chain asynchronously
    expect(cmp.form().submitting()).toBe(false); // ...and is then released, not left submitting forever
  });

  it('reports an unreachable API and keeps the values', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().error(new ProgressEvent('error'));
    await fixture.whenStable();

    expect(el.querySelector('.form-error')?.textContent).toContain('could not be reached');
    expect(author().value).toBe('Ada');
  });

  it('403: explains the missing permission, keeps the session and the values', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author, content } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(null, { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();

    expect(el.querySelector('.form-error[role="alert"]')?.textContent).toContain(
      'does not have permission',
    );
    expect(content()).toContain('Signed in as');
    expect(author().value).toBe('Ada');
  });

  it('401 for a request sent with an earlier token does not end the newer session', async () => {
    // Independent review finding: submit with token A, sign out and sign in again (token B) while the request is
    // pending, then the original request is rejected with 401. Session B must survive and the draft must be kept.
    const {
      fixture,
      el,
      http,
      signedIn,
      signIn,
      fill,
      submitQuote,
      post,
      author,
      text,
      button,
      content,
    } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    const req = post();
    expect(req.request.headers.get('Authorization')).toBe('Bearer tok-abc');

    button('Sign out').click();
    await fixture.whenStable();
    await signIn();
    http.expectOne('/api/auth/login').flush({ ...loginResponse, access_token: 'tok-new' });
    http.expectOne('/api/auth/logout').flush(null, noContent);
    await fixture.whenStable();

    req.flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(content()).toContain('Signed in as');
    expect(el.querySelector('.signin')).toBeNull();
    expect(content()).not.toContain('Your session has ended');
    expect(el.querySelector('.form-error[role="alert"]')?.textContent).toContain('was not added');
    expect(author().value).toBe('Ada');
    expect(text().value).toBe('Hello');

    await submitQuote(); // the retry uses the current session's token
    expect(post().request.headers.get('Authorization')).toBe('Bearer tok-new');
  });

  it('a 401 for an earlier sign-in keeps the newer session even when the server re-issued the same token', async () => {
    const { fixture, el, http, signedIn, signIn, fill, submitQuote, post, button, content } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    const req = post();

    button('Sign out').click();
    await fixture.whenStable();
    await signIn();
    http.expectOne('/api/auth/login').flush(loginResponse); // same access token string as the first sign-in
    http.expectOne('/api/auth/logout').flush(null, noContent);
    await fixture.whenStable();

    req.flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();
    expect(content()).toContain('Signed in as');
    expect(el.querySelector('.form-error[role="alert"]')?.textContent).toContain('was not added');
  });

  it('a 401 for a request that carried no token of ours (session null) keeps the session and does not claim a sign-out', async () => {
    // Independent review finding R3. Simulates the only way this can happen: the request left without the app's
    // token (authInterceptor saw no session), although the component is signed in.
    const { fixture, el, signedIn, fill, submitQuote, post, author, content } = setup();
    await signedIn();
    vi.spyOn(TestBed.inject(AuthService), 'session').mockReturnValueOnce(null);
    await fill('Ada', 'Hello');
    await submitQuote();
    const req = post();
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    const alert = el.querySelector('.form-error[role="alert"]')?.textContent ?? '';
    expect(alert).not.toContain('signed out');
    expect(alert).toContain('was not authorized');
    expect(content()).toContain('Signed in as');
    expect(content()).not.toContain('Your session has ended');
    expect(author().value).toBe('Ada');
  });

  it('401: ends the session, asks to sign in again, focuses the email field and keeps the values', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author, text, email } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(el.querySelector('#signin-notice')?.textContent).toContain('Your session has ended');
    expect(el.querySelector('.signed-in')).toBeNull();
    expect(document.activeElement).toBe(email());
    expect(author().value).toBe('Ada');
    expect(text().value).toBe('Hello');
  });
});

describe('QuoteCreate — mapping server validation errors', () => {
  const problem = (errors: Record<string, string[]>) => ({
    title: 'One or more validation errors occurred.',
    status: 400,
    errors,
  });

  it('shows the server messages on the fields, focuses the first, and keeps the values', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author, text } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(problem({ author: ['Author is not allowed.'], text: ['Text is not allowed.'] }), {
      status: 400,
      statusText: 'Bad Request',
    });
    await fixture.whenStable();

    expect(el.querySelector('#quote-author-error')?.textContent).toContain(
      'Author is not allowed.',
    );
    expect(el.querySelector('#quote-text-error')?.textContent).toContain('Text is not allowed.');
    expect(author().getAttribute('aria-invalid')).toBe('true');
    expect(el.querySelector('.form-error[role="alert"]')?.textContent).toContain(
      'rejected some entries',
    );
    expect(document.activeElement).toBe(author());
    expect(author().value).toBe('Ada');
    expect(text().value).toBe('Hello');
  });

  it('focuses a field that is invalid only because of the server error (errors applied before focus)', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author, text, addButton } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    addButton().focus();
    await submitQuote();
    post().flush(problem({ text: ['Text is not allowed.'] }), {
      status: 400,
      statusText: 'Bad Request',
    });
    await fixture.whenStable();

    expect(document.activeElement).toBe(text());
    expect(text().getAttribute('aria-describedby')).toBe('quote-text-hint quote-text-error');
    expect(el.querySelector('#quote-text-error')?.textContent).toContain('Text is not allowed.');
    expect(author().hasAttribute('aria-invalid')).toBe(false);
  });

  it('matches field names case-insensitively (Author / TEXT)', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(problem({ Author: ['Nope.'], TEXT: ['Also nope.'] }), {
      status: 400,
      statusText: 'Bad Request',
    });
    await fixture.whenStable();

    expect(el.querySelector('#quote-author-error')?.textContent).toContain('Nope.');
    expect(el.querySelector('#quote-text-error')?.textContent).toContain('Also nope.');
  });

  it('keeps client-side errors that exist when the server errors are applied (merge, not replace)', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, cmp } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    cmp.form.author().value.set(''); // now locally invalid (required) while the request is in flight
    post().flush(problem({ author: ['Author is not allowed.'] }), {
      status: 400,
      statusText: 'Bad Request',
    });
    await fixture.whenStable();

    expect(
      cmp.form
        .author()
        .errors()
        .map((e) => e.kind),
    ).toEqual(['required', 'server']);
    const shown = el.querySelector('#quote-author-error')?.textContent ?? '';
    expect(shown).toContain('Author is required.');
    expect(shown).toContain('Author is not allowed.');
  });

  it('editing a field clears that field’s server error only', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, type, author, cmp } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(problem({ author: ['A-msg.'], text: ['T-msg.'] }), {
      status: 400,
      statusText: 'Bad Request',
    });
    await fixture.whenStable();

    await type(author(), 'Ada L');

    expect(el.querySelector('#quote-author-error')?.textContent?.trim()).toBe('');
    expect(author().hasAttribute('aria-invalid')).toBe(false);
    expect(cmp.form.author().errors()).toEqual([]);
    expect(el.querySelector('#quote-text-error')?.textContent).toContain('T-msg.');
    expect(
      cmp.form
        .text()
        .errors()
        .map((e) => e.kind),
    ).toEqual(['server']);
  });

  it('after the server error is cleared by editing, a new submit sends the request again', async () => {
    const { fixture, signedIn, fill, submitQuote, post, type, author, text } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush(problem({ author: ['A-msg.'] }), { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();
    await type(author(), 'Ada L');
    await type(text(), 'Hello again');

    await submitQuote();
    expect(post().request.body).toEqual({ author: 'Ada L', text: 'Hello again' });
  });

  it('a 400 with no recognisable field errors shows a form-level message and keeps the values', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post, author } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    post().flush({ title: 'Bad.' }, { status: 400, statusText: 'Bad Request' });
    await fixture.whenStable();

    expect(el.querySelector('.form-error')?.textContent).toContain('HTTP 400');
    expect(author().value).toBe('Ada');
  });
});

describe('QuoteCreate — accessibility (axe-core)', () => {
  // jsdom has no layout, so colour contrast cannot be computed here; it is covered by the manual browser scan.
  const scan = async (el: HTMLElement) => {
    const results = await axe.run(el, { rules: { 'color-contrast': { enabled: false } } });
    return results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(' | ')}`);
  };

  it('has no violations when signed out and empty', async () => {
    const { fixture, el } = setup();
    await fixture.whenStable();
    expect(await scan(el)).toEqual([]);
  });

  it('has no violations with validation errors shown', async () => {
    const { fixture, el, submitQuote } = setup();
    await fixture.whenStable();
    await submitQuote();
    await fixture.whenStable();
    expect(await scan(el)).toEqual([]);
  });

  it('has no violations signed in, submitting and after success', async () => {
    const { fixture, el, signedIn, fill, submitQuote, post } = setup();
    await signedIn();
    await fill('Ada', 'Hello');
    await submitQuote();
    expect(await scan(el)).toEqual([]);
    post().flush(created, { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(await scan(el)).toEqual([]);
  });
});
