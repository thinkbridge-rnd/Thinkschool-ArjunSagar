import { initials } from './initials';

describe('initials', () => {
  it.each([
    ['Donald Knuth', 'DK'],
    ['Plato', 'P'],
    ['  grace   brewster murray hopper ', 'GH'],
    ['a'.repeat(200), 'A'],
    ['😀 Smile', '😀S'],
    ['   ', '?'],
  ])('%s → %s', (name, expected) => {
    expect(initials(name)).toBe(expected);
  });
});
