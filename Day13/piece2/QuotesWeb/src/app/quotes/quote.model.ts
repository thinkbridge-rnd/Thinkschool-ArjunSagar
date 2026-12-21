/** One quote as returned by GET /api/quotes (Day13/piece1/QuotesApi). The endpoint returns a bare array of these. */
export interface Quote {
  id: number;
  author: string;
  text: string;
}
