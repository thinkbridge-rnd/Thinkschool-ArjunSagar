import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { resolveReturnUrl } from './return-url';

function resolve(raw: string | null): string {
  TestBed.configureTestingModule({ providers: [provideRouter([])] });
  const router = TestBed.inject(Router);
  return router.serializeUrl(resolveReturnUrl(router, raw));
}

describe('resolveReturnUrl', () => {
  it.each([
    ['/quotes/5', '/quotes/5'],
    ['/quotes/2147483647', '/quotes/2147483647'],
    ['/quotes', '/quotes'],
    ['/quotes/', '/quotes'],
    // Invalid ids of the recognized route: the detail panel explains them, and sends no request.
    ['/quotes/abc', '/quotes/abc'],
    ['/quotes/-1', '/quotes/-1'],
    ['/quotes/1.5', '/quotes/1.5'],
    // Percent-encoding is decoded, checked, and the URL rebuilt from the decoded parts.
    ['/quotes/%35', '/quotes/5'],
    ['/%71uotes/5', '/quotes/5'],
  ])('%s → %s', (raw, expected) => expect(resolve(raw)).toBe(expected));

  it.each([
    null, '', ' ', 'quotes/5', './quotes/5', '../quotes/5',
    // other origins
    'https://evil.example/quotes/5', 'http:evil.example', 'javascript:alert(1)', 'data:text/html,x',
    '//evil.example', '//evil.example/quotes/5', '///evil.example', ' //evil.example', '\t//evil.example',
    // backslashes, which browsers treat as slashes
    '/\\evil.example', '\\\\evil.example', '\\/evil.example', '/\\/evil.example', '/quotes\\5', '/quotes/\\evil.example',
    // encoded variants
    '%2F%2Fevil.example', '/%2F%2Fevil.example', '/%2Fevil.example', '/%5Cevil.example', '/%5C%5Cevil.example',
    '/quotes/%2F%2Fevil.example', '/quotes/%5Cevil.example', '/quotes/%252F%252Fevil.example', '/quotes%2F5',
    'https%3A%2F%2Fevil.example', '/quotes/%0d%0aX:1', '/quotes/%00', '/quotes/%', '/quotes/%zz', '/quotes/%c0%af',
    // sign-in loops
    '/sign-in', '/sign-in?returnUrl=%2Fsign-in', '/sign-in/', '/%73ign-in', '/quotes/../sign-in', '/quotes/%2e%2e/sign-in',
    // unexpected destinations
    '/', '/api/quotes/5', '/unknown', '/Quotes/5', '/quotes/5/edit', '/quotes/..', '/quotes/.', '/quotes/%2e%2e',
    '/quotes/5?returnUrl=//evil.example', '/quotes/5#x', '/quotes/5;a=b', '/quotes;a=b/5', '/quotes/5(aux:x)', '/(aux:x)',
    `/quotes/${'9'.repeat(500)}`,
  ])('falls back to /quotes for %j', (raw) => expect(resolve(raw)).toBe('/quotes'));
});
