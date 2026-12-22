import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from './auth.service';

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  return { auth: TestBed.inject(AuthService), http: TestBed.inject(HttpTestingController) };
}

const response = { access_token: 'access-1', refresh_token: 'refresh-1', expires_in: 900 };

describe('AuthService', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  it('starts signed out', () => {
    const { auth } = setup();
    expect(auth.isSignedIn()).toBe(false);
    expect(auth.accessToken()).toBeNull();
  });

  it('POSTs the credentials to /api/auth/login and keeps the access token in memory', () => {
    const { auth, http } = setup();
    let done = false;

    auth.login('a@example.test', 'pw').subscribe(() => (done = true));

    const req = http.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'a@example.test', password: 'pw' });
    req.flush(response);
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });

    expect(done).toBe(true);
    expect(auth.isSignedIn()).toBe(true);
    expect(auth.accessToken()).toBe('access-1');
    expect(auth.userEmail()).toBe('a@example.test');
  });

  it('never writes the token to localStorage or sessionStorage', () => {
    const { auth, http } = setup();
    auth.login('a@example.test', 'pw').subscribe();
    http.expectOne('/api/auth/login').flush(response);
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });

    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('revokes the refresh token it received instead of keeping it', () => {
    const { auth, http } = setup();
    auth.login('a@example.test', 'pw').subscribe();
    http.expectOne('/api/auth/login').flush(response);

    const revoke = http.expectOne('/api/auth/logout');
    expect(revoke.request.method).toBe('POST');
    expect(revoke.request.body).toEqual({ refresh_token: 'refresh-1' });
    revoke.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('still signs in when revoking the refresh token fails', () => {
    const { auth, http } = setup();
    auth.login('a@example.test', 'pw').subscribe();
    http.expectOne('/api/auth/login').flush(response);
    http.expectOne('/api/auth/logout').flush('x', { status: 500, statusText: 'Server Error' });

    expect(auth.isSignedIn()).toBe(true);
  });

  it('stays signed out and surfaces the error when login fails', () => {
    const { auth, http } = setup();
    let status: number | undefined;
    auth
      .login('a@example.test', 'bad')
      .subscribe({ error: (e: { status: number }) => (status = e.status) });
    http
      .expectOne('/api/auth/login')
      .flush({ title: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });

    expect(status).toBe(401);
    expect(auth.isSignedIn()).toBe(false);
    http.expectNone('/api/auth/logout');
  });

  it('signOut clears the token and the email', () => {
    const { auth, http } = setup();
    auth.login('a@example.test', 'pw').subscribe();
    http.expectOne('/api/auth/login').flush(response);
    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });

    auth.signOut();

    expect(auth.isSignedIn()).toBe(false);
    expect(auth.accessToken()).toBeNull();
    expect(auth.userEmail()).toBeNull();
  });
});
