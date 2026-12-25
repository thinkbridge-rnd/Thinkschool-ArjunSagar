import { Injectable, signal } from '@angular/core';

/**
 * Where the user is in the list: the only list state that outlives the page. QuotesStore is destroyed with QuoteExplorer
 * (for example while /sign-in is shown), so without this, being asked to sign in would lose the page and the search.
 * Memory only: a browser reload starts at page 1. Changed only by QuotesStore.
 */
@Injectable({ providedIn: 'root' })
export class QuoteListState {
  readonly #targetPage = signal(1);
  readonly #searchTerm = signal('');

  /** The page most recently requested, whether or not it has loaded. */
  readonly targetPage = this.#targetPage.asReadonly();
  readonly searchTerm = this.#searchTerm.asReadonly();

  setTargetPage(page: number): void {
    this.#targetPage.set(page);
  }

  setSearchTerm(term: string): void {
    this.#searchTerm.set(term);
  }
}
