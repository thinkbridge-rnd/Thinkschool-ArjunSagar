/**
 * One quote as returned by the API (Day13/piece2/QuotesApi): GET /api/quotes returns a bare array of these,
 * GET /api/quotes/{id} returns a single one.
 */
export interface Quote {
  readonly id: number;
  readonly author: string;
  readonly text: string;
}

/** Body of POST /api/quotes. The API trims both values itself; the creator is taken from the token, never from the body. */
export interface CreateQuoteRequest {
  author: string;
  text: string;
}
