import { effect, inject, untracked } from '@angular/core';
import { Router, UrlTree } from '@angular/router';
import { AuthService } from './auth.service';

/**
 * Guards run only while navigating, so they do not notice a session that ends afterwards (Sign out, or a 401 for the
 * current session). When it does:
 * - a navigation to a quote whose guard already passed, but which is still loading its chunk, is aborted, so it cannot
 *   open the quote after sign-out;
 * - if a quote is open, the URL goes back to /quotes (replacing the entry). QuoteExplorer has already removed the panel.
 * The app shell, with the Add-quote dialog and its draft, is not touched. Call once, in an injection context.
 */
export function leaveQuoteOnSignOut(): void {
  const auth = inject(AuthService);
  const router = inject(Router);
  let wasSignedIn = false;

  effect(() => {
    const signedIn = auth.isSignedIn();
    untracked(() => {
      if (wasSignedIn && !signedIn) {
        const pending = router.currentNavigation();
        if (pending && isQuoteDetail(pending.extractedUrl)) pending.abort();
        if (isQuoteDetail(router.parseUrl(router.url))) void router.navigateByUrl('/quotes', { replaceUrl: true });
      }
      wasSignedIn = signedIn;
    });
  });
}

function isQuoteDetail(url: UrlTree): boolean {
  const segments = url.root.children['primary']?.segments ?? [];
  return segments.length > 1 && segments[0].path === 'quotes';
}
