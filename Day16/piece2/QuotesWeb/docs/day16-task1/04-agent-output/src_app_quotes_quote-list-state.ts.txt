import { Injectable, signal } from '@angular/core';

/**
 * Where the user is in the list. It outlives QuoteExplorer, which is destroyed while /sign-in is shown, so being asked
 * to sign in does not lose the page or the search. Memory only: a browser reload starts at page 1, as before.
 */
@Injectable({ providedIn: 'root' })
export class QuoteListState {
  /** The page most recently requested. */
  readonly targetPage = signal(1);
  readonly searchTerm = signal('');
}
