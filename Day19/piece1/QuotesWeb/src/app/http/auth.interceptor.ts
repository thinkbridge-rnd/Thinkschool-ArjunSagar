import { HttpContext, HttpContextToken, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { DOCUMENT, inject } from '@angular/core';
import { AuthService } from '../auth/auth.service';

/**
 * Stamped by authInterceptor on a request it authorized: the AuthService session id whose token it attached.
 * Null (the default) means the request carries no token of ours.
 */
export const AUTH_SESSION = new HttpContextToken<number | null>(() => null);

/**
 * The protected endpoints this app calls, by method and exact normalized path. Everything else, including the public
 * GETs and /api/auth/login, /api/auth/logout, is sent without a token.
 */
const PROTECTED_ENDPOINTS: readonly { method: string; path: string }[] = [{ method: 'POST', path: '/api/quotes' }];

/**
 * Attaches `Authorization: Bearer <token>` to protected requests only:
 * - same origin as the page: a relative URL, or an absolute one with exactly this origin (never another host, port
 *   or scheme, including protocol-relative `//host/...`);
 * - method and normalized path (dot segments resolved, query ignored) on PROTECTED_ENDPOINTS; anything that does not
 *   match exactly (a trailing slash, different case, percent-encoding) is sent without a token, so it fails closed;
 * - no Authorization header already set: an explicit header is never replaced, and the request is not stamped with
 *   our session, so a 401 for it is never attributed to the user's sign-in;
 * - signed in.
 *
 * Every execution gets its own copy of the HttpContext, with AUTH_SESSION set to the session it actually attached, or
 * explicitly null. HttpContext is mutable and one HttpRequest (and its context) is shared by every subscription to the
 * same HttpClient Observable, so writing into req.context would let a later subscription, or the caller, change the
 * session a pending request is attributed to (independent review finding R1). Other context entries are copied.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const session =
    req.headers.has('Authorization') || !isProtected(req, inject(DOCUMENT)) ? null : inject(AuthService).session();
  const context = copyContext(req.context).set(AUTH_SESSION, session?.id ?? null);

  return next(
    session === null
      ? req.clone({ context })
      : req.clone({ context, setHeaders: { Authorization: `Bearer ${session.token}` } }),
  );
};

function copyContext(source: HttpContext): HttpContext {
  const copy = new HttpContext();
  for (const token of source.keys()) copy.set(token, source.get(token));
  return copy;
}

function isProtected(req: HttpRequest<unknown>, document: Document): boolean {
  const pageOrigin = document.location?.origin;
  if (!pageOrigin || pageOrigin === 'null') return false;

  let url: URL;
  try {
    url = new URL(req.url, document.baseURI);
  } catch {
    return false;
  }
  if (url.origin !== pageOrigin) return false;

  const method = req.method.toUpperCase();
  return PROTECTED_ENDPOINTS.some((e) => e.method === method && e.path === url.pathname);
}
