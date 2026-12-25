import { HttpClient, HttpContext, HttpContextToken, HttpHeaders } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from '../auth/auth.service';
import { ApiError } from './api-error';
import { AUTH_SESSION } from './auth.interceptor';
import { provideApiHttp } from './provide-api-http';

function setup() {
  TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
  const http = TestBed.inject(HttpTestingController);
  const client = TestBed.inject(HttpClient);
  const auth = TestBed.inject(AuthService);
  const signIn = (token: string) => {
    auth.login('writer@example.test', 'pw').subscribe();
    const login = http.expectOne('/api/auth/login');
    expect(login.request.headers.has('Authorization')).toBe(false);
    login.flush({ access_token: token, refresh_token: 'r', expires_in: 900 });
    const logout = http.expectOne('/api/auth/logout');
    expect(logout.request.headers.has('Authorization')).toBe(false);
    logout.flush(null, { status: 204, statusText: 'No Content' });
  };
  return { http, client, auth, signIn };
}

describe('authInterceptor', () => {
  const origin = () => document.location.origin;

  it('attaches the current token to POST /api/quotes and stamps the request with that session', () => {
    const { http, client, auth, signIn } = setup();
    signIn('tok-1');
    client.post('/api/quotes', {}).subscribe();
    const req = http.expectOne('/api/quotes');
    expect(req.request.headers.get('Authorization')).toBe('Bearer tok-1');
    expect(req.request.context.get(AUTH_SESSION)).toBe(auth.session()!.id);
  });

  it.each([
    ['an absolute same-origin URL', () => `${origin()}/api/quotes`],
    ['a path with dot segments that normalizes to /api/quotes', () => '/api/x/../quotes'],
    ['a query string (the path is what is matched)', () => '/api/quotes?x=1'],
  ])('attaches it for %s', (_, url) => {
    const { http, client, signIn } = setup();
    signIn('tok-1');
    client.post(url(), {}).subscribe();
    expect(http.expectOne(() => true).request.headers.get('Authorization')).toBe('Bearer tok-1');
  });

  it.each([
    ['GET /api/quotes (public list)', 'GET', () => '/api/quotes?page=1&size=10'],
    ['GET /api/quotes/7 (public detail)', 'GET', () => '/api/quotes/7'],
    ['POST /api/auth/login', 'POST', () => '/api/auth/login'],
    ['POST /api/auth/logout', 'POST', () => '/api/auth/logout'],
    ['DELETE /api/quotes (not a protected endpoint of this app)', 'DELETE', () => '/api/quotes'],
    ['another origin', 'POST', () => 'https://attacker.example/api/quotes'],
    ['a protocol-relative URL to another host', 'POST', () => '//attacker.example/api/quotes'],
    ['the same host on another port', 'POST', () => `${origin().replace(/:\d+$/, '')}:1/api/quotes`],
    ['another scheme on the same host', 'POST', () => origin().replace(/^http:/, 'https:') + '/api/quotes'],
    ['a trailing slash (fails closed)', 'POST', () => '/api/quotes/'],
    ['a different case (fails closed)', 'POST', () => '/API/quotes'],
    ['a percent-encoded path (fails closed)', 'POST', () => '/api/%71uotes'],
  ])('does not attach it to %s', (_, method, url) => {
    const { http, client, signIn } = setup();
    signIn('tok-1');
    client.request(method, url(), { body: {} }).subscribe({ error: () => undefined });
    const req = http.expectOne(() => true);
    expect(req.request.headers.has('Authorization')).toBe(false);
    expect(req.request.context.get(AUTH_SESSION)).toBeNull();
  });

  it('sends POST /api/quotes without a token while signed out', () => {
    const { http, client } = setup();
    client.post('/api/quotes', {}).subscribe({ error: () => undefined });
    expect(http.expectOne('/api/quotes').request.headers.has('Authorization')).toBe(false);
  });

  it('never replaces an explicit Authorization header, and a 401 for it is not attributed to the sign-in', () => {
    const { http, client, signIn } = setup();
    signIn('tok-1');
    let error: unknown;
    client
      .post('/api/quotes', {}, { headers: new HttpHeaders({ Authorization: 'Bearer caller-supplied' }) })
      .subscribe({ error: (e: unknown) => (error = e) });
    const req = http.expectOne('/api/quotes');
    expect(req.request.headers.get('Authorization')).toBe('Bearer caller-supplied');
    req.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect((error as ApiError).session).toBeNull();
  });

  describe('session isolation per execution (independent review finding R1)', () => {
    it('two subscriptions to one Observable under different sessions keep their own session; a later signed-out one has none', () => {
      const { http, client, auth, signIn } = setup();
      const errors: ApiError[] = [];
      const capture = { error: (e: ApiError) => errors.push(e) };
      const create$ = client.post('/api/quotes', {}); // one HttpRequest object, shared by every subscription

      signIn('tok-a');
      const sessionA = auth.session()!.id;
      create$.subscribe(capture);
      auth.signOut();
      signIn('tok-b');
      const sessionB = auth.session()!.id;
      create$.subscribe(capture);
      auth.signOut();
      create$.subscribe(capture);

      const [reqA, reqB, reqSignedOut] = http.match('/api/quotes');
      expect(reqA.request.headers.get('Authorization')).toBe('Bearer tok-a');
      expect(reqB.request.headers.get('Authorization')).toBe('Bearer tok-b');
      expect(reqSignedOut.request.headers.has('Authorization')).toBe(false);

      reqA.flush(null, { status: 401, statusText: 'Unauthorized' }); // the delayed 401 for the first request
      reqB.flush(null, { status: 401, statusText: 'Unauthorized' });
      reqSignedOut.flush(null, { status: 401, statusText: 'Unauthorized' });
      expect(errors.map((e) => e.session)).toEqual([sessionA, sessionB, null]);
    });

    it('session metadata supplied by the caller is cleared when no token is attached, and other context entries are kept', () => {
      const { http, client, signIn } = setup();
      const OTHER = new HttpContextToken<string>(() => 'default');
      const context = new HttpContext().set(AUTH_SESSION, 99).set(OTHER, 'kept');
      const errors: ApiError[] = [];
      const capture = { error: (e: ApiError) => errors.push(e) };

      client.post('/api/quotes', {}, { context }).subscribe(capture); // signed out
      signIn('tok-a');
      client
        .post('/api/quotes', {}, { context, headers: new HttpHeaders({ Authorization: 'Bearer caller' }) })
        .subscribe(capture);
      client.post('/api/quotes', {}, { context }).subscribe(capture); // ours: attached

      const reqs = http.match('/api/quotes');
      expect(reqs.map((r) => r.request.context.get(OTHER))).toEqual(['kept', 'kept', 'kept']);
      for (const r of reqs) r.flush(null, { status: 401, statusText: 'Unauthorized' });
      expect(errors.map((e) => e.session)).toEqual([null, null, expect.any(Number)]);
      expect(errors[2].session).not.toBe(99);
      expect(context.get(AUTH_SESSION)).toBe(99); // the caller's own context object is not modified
    });
  });

  it('reads the token at send time: a new sign-in gets a new session id even when the token is the same', () => {
    const { http, client, auth, signIn } = setup();
    signIn('same-token');
    const first = auth.session()!.id;
    auth.signOut();
    signIn('same-token');
    expect(auth.session()!.id).not.toBe(first);
    client.post('/api/quotes', {}).subscribe();
    expect(http.expectOne('/api/quotes').request.context.get(AUTH_SESSION)).toBe(auth.session()!.id);
  });
});
