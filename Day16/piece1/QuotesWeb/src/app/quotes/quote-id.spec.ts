import { MAX_QUOTE_ID, parseQuoteId } from './quote-id';

describe('parseQuoteId', () => {
  it.each([
    ['1', 1],
    ['41', 41],
    ['2147483647', MAX_QUOTE_ID],
  ])('accepts %s', (raw, id) => expect(parseQuoteId(raw)).toBe(id));

  it.each([
    null, undefined, '', ' ', '0', '-1', '-0', '2147483648', '9999999999', '99999999999999999999', 'abc', '1abc', '1.5', '1.0',
    '1e0', '0x1', 'NaN', 'Infinity', '1,2', '1/2', '1\n', '١', '１',
  ])('rejects %j', (raw) => expect(parseQuoteId(raw)).toBeNull());

  it.each(['01', '007', '+1', ' 1', '1 '])('rejects %j, although the API itself accepts such spellings of an int', (raw) =>
    expect(parseQuoteId(raw)).toBeNull());
});
