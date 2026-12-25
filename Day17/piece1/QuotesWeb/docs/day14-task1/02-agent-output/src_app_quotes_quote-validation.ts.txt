import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';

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

/** Fails with { maxlength } when the TRIMMED value is longer than `max` UTF-16 units (string.Length in .NET). */
export function maxTrimmedLength(max: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const actualLength = dotnetTrim(String(control.value ?? '')).length;
    return actualLength > max ? { maxlength: { requiredLength: max, actualLength } } : null;
  };
}
