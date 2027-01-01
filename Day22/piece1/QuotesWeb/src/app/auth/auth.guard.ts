import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { resolveReturnUrl } from './return-url';

/**
 * Lets signed-in users through; sends everyone else to /sign-in, remembering where they were going.
 * This decides what the UI shows. It is NOT a security boundary: GET /api/quotes/{id} is public, and anything that must
 * be protected has to be protected by the API (as POST /api/quotes is).
 */
export const authGuard: CanActivateFn = (_route, state) =>
  inject(AuthService).isSignedIn() ||
  inject(Router).createUrlTree(['/sign-in'], { queryParams: { returnUrl: state.url } });

/** /sign-in has nothing to offer someone who is signed in: continue to where they were going. */
export const signedOutGuard: CanActivateFn = (route) =>
  !inject(AuthService).isSignedIn() || resolveReturnUrl(inject(Router), route.queryParamMap.get('returnUrl'));
