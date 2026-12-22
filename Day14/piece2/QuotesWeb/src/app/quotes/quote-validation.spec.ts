import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl } from '@angular/forms';
import { form } from '@angular/forms/signals';
import {
  AUTHOR_MAX_LENGTH,
  TEXT_MAX_LENGTH,
  dotnetTrim,
  isDotnetWhitespace,
  quoteSchema,
  requiredTrimmed,
} from './quote-validation';

// Every UTF-16 unit for which .NET (10.0) char.IsWhiteSpace is true, enumerated from the runtime over U+0000–U+FFFF.
const DOTNET_WHITESPACE = [
  ...range(0x0009, 0x000d),
  0x0020,
  0x0085,
  0x00a0,
  0x1680,
  ...range(0x2000, 0x200a),
  0x2028,
  0x2029,
  0x202f,
  0x205f,
  0x3000,
];

function range(from: number, to: number): number[] {
  return Array.from({ length: to - from + 1 }, (_, i) => from + i);
}

describe('dotnetTrim', () => {
  it('treats exactly the characters .NET treats as whitespace as whitespace (all 65,536 UTF-16 units)', () => {
    const found: number[] = [];
    for (let code = 0; code <= 0xffff; code++) if (isDotnetWhitespace(code)) found.push(code);
    expect(found).toEqual(DOTNET_WHITESPACE);
  });

  it.each(
    DOTNET_WHITESPACE.map(
      (code) => [`U+${code.toString(16).toUpperCase().padStart(4, '0')}`, code] as const,
    ),
  )('strips %s from both ends', (_label, code) => {
    const ch = String.fromCharCode(code);
    expect(dotnetTrim(`${ch}${ch}a b${ch}`)).toBe('a b');
  });

  it('strips U+0085 (NEXT LINE), which JavaScript trim() keeps', () => {
    expect('\u0085a'.trim()).toBe('\u0085a');
    expect(dotnetTrim('\u0085a\u0085')).toBe('a');
  });

  it('keeps U+FEFF (BOM / zero width no-break space), which JavaScript trim() strips but .NET does not', () => {
    expect('\ufeffa'.trim()).toBe('a');
    expect(dotnetTrim('\ufeffa\ufeff')).toBe('\ufeffa\ufeff');
  });

  it('keeps zero-width space U+200B and the Mongolian vowel separator U+180E, which .NET does not treat as whitespace', () => {
    expect(dotnetTrim('\u200ba\u200b')).toBe('\u200ba\u200b');
    expect(dotnetTrim('\u180ea\u180e')).toBe('\u180ea\u180e');
  });

  it('only trims the ends, not the inside', () => {
    expect(dotnetTrim('  a \t b\n ')).toBe('a \t b');
  });

  it('returns an empty string for empty and whitespace-only input', () => {
    expect(dotnetTrim('')).toBe('');
    expect(dotnetTrim(' \t\r\n\u3000\u0085')).toBe('');
  });
});

// Still used by the sign-in form, which stays on Reactive Forms.
describe('requiredTrimmed', () => {
  const check = (v: string) => requiredTrimmed(new FormControl(v));

  it('rejects empty and whitespace-only values, including .NET-only whitespace such as U+0085', () => {
    expect(check('')).toEqual({ required: true });
    expect(check('   ')).toEqual({ required: true });
    expect(check('\u0085\u3000\u2029')).toEqual({ required: true });
  });

  it('accepts a value that only JavaScript would call blank (U+FEFF is content to the API)', () => {
    expect(check('\ufeff')).toBeNull();
  });

  it('accepts real content', () => {
    expect(check(' a ')).toBeNull();
  });
});

describe('quoteSchema (Signal Forms)', () => {
  const check = (author: string, text = 'ok') => {
    const quote = TestBed.runInInjectionContext(() => form(signal({ author, text }), quoteSchema));
    const messages = (field: typeof quote.author) =>
      field()
        .errors()
        .map((e) => e.message);
    return { quote, author: messages(quote.author), text: messages(quote.text) };
  };
  const tooLong = (label: string, max: number) => [`${label} must be at most ${max} characters.`];

  it('rejects empty and whitespace-only values, including .NET-only whitespace such as U+0085', () => {
    expect(check('').author).toEqual(['Author is required.']);
    expect(check('   ').author).toEqual(['Author is required.']);
    expect(check('a', '\u0085\u3000\u2029').text).toEqual(['Text is required.']);
  });

  it('accepts a value that only JavaScript would call blank (U+FEFF is content to the API), and real content', () => {
    expect(check('\ufeff').author).toEqual([]);
    expect(check(' a ').author).toEqual([]);
  });

  it('accepts exactly 200 author / 1000 text characters and rejects 201 / 1001', () => {
    expect(check('a'.repeat(200), 'b'.repeat(1000))).toMatchObject({ author: [], text: [] });
    expect(check('a'.repeat(201), 'b'.repeat(1001))).toMatchObject({
      author: tooLong('Author', AUTHOR_MAX_LENGTH),
      text: tooLong('Text', TEXT_MAX_LENGTH),
    });
  });

  it('measures the trimmed value: 200 characters padded with any .NET whitespace still passes', () => {
    expect(check(`  \t${'a'.repeat(200)}\u0085\u3000\n`).author).toEqual([]);
  });

  it('does not trim U+FEFF, so 200 characters plus a BOM is 201 and fails (as the API would decide)', () => {
    expect(check(`${'a'.repeat(200)}\ufeff`).author).toEqual(tooLong('Author', 200));
  });

  it('counts UTF-16 code units like .NET string.Length: an emoji is 2', () => {
    expect(check('😀'.repeat(100)).author).toEqual([]); // 200 units
    expect(check('😀'.repeat(101)).author).toEqual(tooLong('Author', 200)); // 202 units
  });

  it('keeps whitespace inside the value in the count', () => {
    expect(check(`${'a'.repeat(100)} ${'a'.repeat(100)}`).author).toEqual(tooLong('Author', 200));
  });

  it('marks both fields required (native required attribute) and sets no length limit attribute', () => {
    const { quote } = check('');
    expect(quote.author().required()).toBe(true);
    expect(quote.text().required()).toBe(true);
    expect(quote.author().maxLength?.()).toBeUndefined(); // would become maxlength="200" on the input
  });

  it('reports one error per field, so the REQUIRED metadata does not duplicate the required message', () => {
    expect(check('', '').quote.author().errors()).toHaveLength(1);
  });
});
