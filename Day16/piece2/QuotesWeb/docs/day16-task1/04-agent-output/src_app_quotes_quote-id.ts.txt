/** The API's id is a C# int (`/api/quotes/{id:int}`); identity values start at 1. */
export const MAX_QUOTE_ID = 2147483647;

/**
 * The `:id` route parameter as a quote id, or null when it is not the canonical decimal form of 1…2147483647.
 *
 * Deliberately stricter than the API, whose `{id:int}` constraint also accepts `01`, `+1` and `%201` as quote 1: every
 * quote has exactly one URL here. It also never lets an empty id through: GET /api/quotes/ answers with the LIST.
 */
export function parseQuoteId(raw: string | null | undefined): number | null {
  if (typeof raw !== 'string' || !/^[1-9]\d{0,9}$/.test(raw)) return null;
  const id = Number(raw);
  return id <= MAX_QUOTE_ID ? id : null;
}
