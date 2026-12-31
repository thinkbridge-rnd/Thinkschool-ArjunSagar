import { HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';
import { toApiError } from './api-error';
import { AUTH_SESSION } from './auth.interceptor';

/**
 * Turns the final HttpErrorResponse (after any retries) into an ApiError, tagged with the session that authorized
 * the request. Placed between authInterceptor (outer) and retryInterceptor (inner), so it maps only what retry gave up on.
 * The session is read when the request is forwarded, not when the error arrives, so nothing that happens while the
 * request is pending can change it.
 */
export const errorMappingInterceptor: HttpInterceptorFn = (req, next) => {
  const session = req.context.get(AUTH_SESSION);
  return next(req).pipe(catchError((error: unknown) => throwError(() => toApiError(error, session))));
};
