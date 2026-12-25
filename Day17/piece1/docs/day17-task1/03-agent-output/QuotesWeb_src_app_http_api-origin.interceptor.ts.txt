import { HttpInterceptorFn } from '@angular/common/http';
import { InjectionToken, inject } from '@angular/core';
import { environment } from '../../environments/environment';

/** Origin of the API, without a trailing slash; empty when the API is served from the page's own origin. */
export const API_ORIGIN = new InjectionToken<string>('API_ORIGIN', { factory: () => environment.apiOrigin });

/**
 * Sends the app's relative `/api/...` requests to API_ORIGIN. It runs last, so the other interceptors still see the
 * relative URL: authInterceptor keeps its same-origin rule, and a token can only go to this one configured origin.
 */
export const apiOriginInterceptor: HttpInterceptorFn = (req, next) =>
  next(req.url.startsWith('/api/') ? req.clone({ url: inject(API_ORIGIN) + req.url }) : req);
