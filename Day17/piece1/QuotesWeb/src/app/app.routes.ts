import { Routes, UrlMatchResult, UrlSegment } from '@angular/router';
import { authGuard, signedOutGuard } from './auth/auth.guard';
import { NotFound } from './not-found';
import { QuoteExplorer } from './quotes/quote-explorer';

/**
 * `/quotes/`: a missing id is the list. The browser's Location drops one trailing slash, but a URL navigated to inside the
 * app (or `/quotes//`) keeps an empty segment, which `:id` would match as '' (correction C2).
 */
function emptySegment(segments: UrlSegment[]): UrlMatchResult | null {
  return segments.length === 1 && segments[0].path === '' ? { consumed: segments } : null;
}

/**
 * The quote is a child of the list, so both stay on screen side by side and the list keeps its state while quotes are
 * opened, switched and closed.
 *
 * QuoteDetail and SignInPage are reached ONLY through these dynamic imports. Importing either as a value anywhere else
 * would move it into the initial bundle (QuoteExplorer uses `import type`). No preloading strategy is configured.
 */
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'quotes' },
  {
    path: 'quotes',
    component: QuoteExplorer,
    children: [
      { matcher: emptySegment, redirectTo: '/quotes' },
      {
        path: ':id', // the API's numeric `id`: GET /api/quotes/{id}
        canActivate: [authGuard],
        loadComponent: () => import('./quotes/quote-detail').then((m) => m.QuoteDetail),
      },
    ],
  },
  {
    path: 'sign-in',
    title: 'Sign in · Quotes Explorer',
    canActivate: [signedOutGuard],
    loadComponent: () => import('./auth/sign-in-page').then((m) => m.SignInPage),
  },
  { path: '**', title: 'Page not found · Quotes Explorer', component: NotFound },
];
