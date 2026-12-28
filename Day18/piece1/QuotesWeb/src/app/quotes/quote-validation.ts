import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import {
  REQUIRED,
  maxLengthError,
  metadata,
  requiredError,
  schema,
  validate,
} from '@angular/forms/signals';

/** Mirrors Quote.MaxAuthorLength / Quote.MaxTextLength in QuotesApi/Models/Quote.cs. */
export const AUTHOR_MAX_LENGTH = 200;
export const TEXT_MAX_LENGTH = 1000;

/**
 * True for exactly the UTF-16 code units for which .NET's char.IsWhiteSpace returns true (enumerated from the
 * runtime: U+0009–U+000D, U+0020, U+0085, U+00A0, U+1680, U+2000–U+200A, U+2028, U+2029, U+202F, U+205F, U+3000).
 * JavaScript's String.prototype.trim differs: it also strips U+FEFF and does not strip U+0085.
 */
export function isDotnetWhitespace(code: number): boolean {
  return (
    (code >= 0x0009 && code <= 0x000d) ||
    code === 0x0020 ||
    code === 0x0085 ||
    code === 0x00a0 ||
    code === 0x1680 ||
    (code >= 0x2000 && code <= 0x200a) ||
    code === 0x2028 ||
    code === 0x2029 ||
    code === 0x202f ||
    code === 0x205f ||
    code === 0x3000
  );
}

/** The equivalent of C# string.Trim(): what QuotesApi does to Author and Text before validating and storing them. */
export function dotnetTrim(value: string): string {
  let start = 0;
  let end = value.length;
  while (start < end && isDotnetWhitespace(value.charCodeAt(start))) start++;
  while (end > start && isDotnetWhitespace(value.charCodeAt(end - 1))) end--;
  return value.slice(start, end);
}

/** Fails with { required: true } when the value is empty after a .NET-style trim (the server's "X is required."). */
export const requiredTrimmed: ValidatorFn = (control: AbstractControl): ValidationErrors | null =>
  dotnetTrim(String(control.value ?? '')).length === 0 ? { required: true } : null;

/** The create-quote form's model: exactly the body of POST /api/quotes, before trimming. */
export interface QuoteDraft {
  author: string;
  text: string;
}

/**
 * Signal Forms schema for the create-quote form, mirroring the API's rules on the .NET-trimmed value:
 * required, and at most AUTHOR_MAX_LENGTH / TEXT_MAX_LENGTH UTF-16 units.
 *
 * The built-in required() and maxLength() rules are deliberately not used: required() treats "   " as filled, and
 * maxLength() counts the untrimmed value and makes [formField] write a native maxlength attribute, which would stop
 * typing at the limit and count surrounding whitespace. One custom rule per field produces at most one error, so
 * no message is ever duplicated. The REQUIRED metadata only marks the field as required (the native `required`
 * attribute, announced by screen readers); it adds no validator of its own.
 */
export const quoteSchema = schema<QuoteDraft>((quote) => {
  const fields = [
    [quote.author, 'Author', AUTHOR_MAX_LENGTH],
    [quote.text, 'Text', TEXT_MAX_LENGTH],
  ] as const;

  for (const [path, label, max] of fields) {
    metadata(path, REQUIRED, () => true);
    validate(path, ({ value }) => {
      const length = dotnetTrim(value()).length;
      if (length === 0) return requiredError({ message: `${label} is required.` });
      if (length > max)
        return maxLengthError(max, { message: `${label} must be at most ${max} characters.` });
      return undefined;
    });
  }
});
