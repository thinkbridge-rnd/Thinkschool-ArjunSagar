/**
 * One quote as returned by the API (Day13/piece2/QuotesApi): GET /api/quotes returns a bare array of these,
 * GET /api/quotes/{id} returns a single one.
 */
export interface Quote {
  id: number;
  author: string;
  text: string;
}
