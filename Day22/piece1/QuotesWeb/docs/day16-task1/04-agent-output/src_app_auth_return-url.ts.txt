import { Router, UrlTree } from '@angular/router';

/**
 * One plain path token: `7`, but also `abc`, `-1` or `1.5`, so that a visitor sent to sign in from a mistyped quote link
 * comes back to that link's "not a valid quote link" message. Never a slash, backslash, dot segment or control character.
 */
const QUOTE_SEGMENT = /^[+-]?[A-Za-z0-9]{1,32}(?:\.[A-Za-z0-9]{1,32})?$/;

/**
 * Where to go after signing in. `raw` comes from the address bar, so it is untrusted: it is parsed, compared with the
 * only destinations this app sends there (/quotes and /quotes/{segment}), and the result is REBUILT from the checked
 * parts; the original string is never navigated to. Everything else falls back to /quotes: other origins, `//host`,
 * backslashes, /sign-in (a loop), unknown routes, and any query, fragment, matrix parameter or extra segment.
 */
export function resolveReturnUrl(router: Router, raw: string | null): UrlTree {
  const segment = quoteSegmentOf(router, raw);
  return router.createUrlTree(segment === null ? ['/quotes'] : ['/quotes', segment]);
}

function quoteSegmentOf(router: Router, raw: string | null): string | null {
  if (raw === null || !raw.startsWith('/') || raw.startsWith('//') || raw.includes('\\')) return null;

  let tree: UrlTree;
  try {
    tree = router.parseUrl(raw);
  } catch {
    return null; // e.g. a malformed percent-encoding
  }
  if (tree.fragment !== null || tree.queryParamMap.keys.length > 0) return null;

  const outlets = Object.keys(tree.root.children);
  if (outlets.length !== 1 || outlets[0] !== 'primary') return null;
  const { segments, children } = tree.root.children['primary'];
  if (Object.keys(children).length > 0 || segments.length !== 2) return null;
  if (segments.some((s) => Object.keys(s.parameters).length > 0)) return null;

  return segments[0].path === 'quotes' && QUOTE_SEGMENT.test(segments[1].path) ? segments[1].path : null;
}
