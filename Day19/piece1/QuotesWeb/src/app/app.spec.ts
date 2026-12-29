import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { App } from './app';
import { routes } from './app.routes';
import { installDialogShim } from './shared/dialog-shim';
import { provideApiHttp } from './http/provide-api-http';

function setup() {
  installDialogShim();
  TestBed.configureTestingModule({
    providers: [provideApiHttp(), provideHttpClientTesting(), provideRouter(routes, withComponentInputBinding())],
  });
  const fixture = TestBed.createComponent(App);
  TestBed.inject(Router).initialNavigation(); // what bootstrapping does
  const http = TestBed.inject(HttpTestingController);
  const el = fixture.nativeElement as HTMLElement;
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.trim() === label) as HTMLButtonElement;
  const createDialog = () => el.querySelector<HTMLDialogElement>('dialog.modal:not(.small)')!;
  const type = async (selector: string, value: string) => {
    const input = el.querySelector<HTMLInputElement>(selector)!;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  };
  const submit = async (selector: string) => {
    el.querySelector<HTMLFormElement>(selector)!.dispatchEvent(new Event('submit', { cancelable: true }));
    await fixture.whenStable();
  };
  const loadList = async (quotes = [{ id: 1, author: 'Old', text: 'Old quote' }]) => {
    await fixture.whenStable();
    http.expectOne('/api/quotes?page=1&size=10').flush(quotes);
    await fixture.whenStable();
  };
  const openCreate = async () => {
    button('Add quote').click();
    await fixture.whenStable();
  };
  return { fixture, http, el, button, createDialog, type, submit, loadList, openCreate };
}

describe('App', () => {
  it('renders the branded header, the page heading, the Add quote button and the quote explorer', async () => {
    const { fixture, el, http, button } = setup();
    await fixture.whenStable();
    expect(el.querySelector('h1')?.textContent).toBe('Quotes Explorer');
    expect(el.querySelector('main h2')?.textContent).toBe('Explore quotes');
    expect(button('Add quote').getAttribute('aria-haspopup')).toBe('dialog');
    expect(el.querySelector('app-quote-explorer')).not.toBeNull();
    http.expectOne('/api/quotes?page=1&size=10').flush([]);
  });

  it('does not show the creation form until Add quote opens the dialog', async () => {
    const { el, createDialog, loadList, openCreate } = setup();
    await loadList();
    expect(createDialog().open).toBe(false);
    expect(createDialog().getAttribute('aria-labelledby')).toBe('create-heading');

    await openCreate();

    expect(createDialog().open).toBe(true);
    expect(el.querySelector('#create-heading')?.textContent).toBe('Add a quote');
  });

  it('opening while signed out focuses the sign-in email; Close returns focus to Add quote', async () => {
    const { fixture, el, button, createDialog, loadList, openCreate } = setup();
    await loadList();

    await openCreate();
    expect(document.activeElement).toBe(el.querySelector('#signin-email'));

    el.querySelector<HTMLButtonElement>('button[aria-label="Close add quote panel"]')!.click();
    await fixture.whenStable();
    expect(createDialog().open).toBe(false);
    expect(document.activeElement).toBe(button('Add quote'));
  });

  it('keeps a half-written quote when the dialog is closed and reopened', async () => {
    const { fixture, el, createDialog, type, loadList, openCreate } = setup();
    await loadList();
    await openCreate();
    await type('#quote-author', 'Draft author');
    await type('#quote-text', 'Draft text');

    createDialog().close(); // what Escape does
    await fixture.whenStable();
    await openCreate();

    expect(el.querySelector<HTMLInputElement>('#quote-author')!.value).toBe('Draft author');
    expect(el.querySelector<HTMLTextAreaElement>('#quote-text')!.value).toBe('Draft text');
  });

  it('the header sign-in and the panel sign-in never share element ids', async () => {
    const { fixture, el, loadList, openCreate, createDialog, button } = setup();
    await loadList();
    await openCreate();
    createDialog().close();
    await fixture.whenStable();

    button('Sign in').click();
    await fixture.whenStable();

    expect(el.querySelectorAll('#signin-email').length).toBe(1); // the (closed) Add-quote panel's
    expect(el.querySelectorAll('#header-signin-email').length).toBe(1);
    const ids = Array.from(el.querySelectorAll('[id]')).map((n) => n.id);
    expect(ids.length).toBe(new Set(ids).size);
    expect(document.activeElement).toBe(el.querySelector('#header-signin-email'));
  });

  it('create → list reload → View created quote closes the dialog and opens the quote by id', async () => {
    const { fixture, el, http, button, createDialog, type, submit, loadList, openCreate } = setup();
    await loadList();
    await openCreate();

    await type('#signin-email', 'writer@example.test');
    await type('#signin-password', 'throwaway-pw');
    await submit('.signin');
    http.expectOne('/api/auth/login').flush({ access_token: 't', refresh_token: 'r', expires_in: 900 });
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(el.querySelector('app-auth-control')?.textContent).toContain('writer@example.test'); // header follows

    await type('#quote-author', 'New Author');
    await type('#quote-text', 'Brand new quote');
    await submit('.quote-form');
    http.expectOne('/api/quotes').flush({ id: 41, author: 'New Author', text: 'Brand new quote' }, { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    http.expectOne('/api/quotes?page=1&size=10').flush([{ id: 1, author: 'Old', text: 'Old quote' }]); // the new quote is on a later page
    await fixture.whenStable();
    expect(el.querySelectorAll('li.card').length).toBe(1);

    button('View created quote').click();
    await fixture.whenStable();
    await fixture.whenStable();
    expect(createDialog().open).toBe(false);
    http.expectOne('/api/quotes/41').flush({ id: 41, author: 'New Author', text: 'Brand new quote' });
    await fixture.whenStable();

    expect(el.querySelector('app-quote-detail')?.textContent).toContain('Brand new quote');
    expect(document.activeElement).toBe(el.querySelector('#quote-detail-title')); // not sent back to Add quote
    http.verify();
  });

  it('a 401 inside the dialog keeps the dialog open, the values, and signs the header out', async () => {
    const { fixture, el, http, createDialog, type, submit, loadList, openCreate } = setup();
    await loadList();
    await openCreate();
    await type('#signin-email', 'writer@example.test');
    await type('#signin-password', 'pw');
    await submit('.signin');
    http.expectOne('/api/auth/login').flush({ access_token: 't', refresh_token: 'r', expires_in: 900 });
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    await type('#quote-author', 'Kept author');
    await type('#quote-text', 'Kept text');
    await submit('.quote-form');
    http.expectOne('/api/quotes').flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();

    expect(createDialog().open).toBe(true);
    expect(el.querySelector<HTMLInputElement>('#quote-author')!.value).toBe('Kept author');
    expect(el.querySelector<HTMLTextAreaElement>('#quote-text')!.value).toBe('Kept text');
    expect(el.querySelector('app-auth-control')?.textContent).toContain('Sign in');
    expect(document.activeElement).toBe(el.querySelector('#signin-email'));
  });
});
