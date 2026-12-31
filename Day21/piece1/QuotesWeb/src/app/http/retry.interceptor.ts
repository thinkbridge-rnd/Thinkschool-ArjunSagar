import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { retry, throwError, timer } from 'rxjs';

/**
 * Retry policy for idempotent reads.
 * - Only GET. HEAD, POST, PUT, PATCH and DELETE are never retried.
 * - Only transient statuses: 0 (no response), 408, 429, 502, 503, 504. Never 500 or any other 4xx.
 * - At most 2 retries (3 attempts). Backoff 500 ms, then 1000 ms.
 * - A valid Retry-After (delta-seconds or HTTP-date) on the failed response is honoured: the retry waits
 *   max(backoff, Retry-After). If Retry-After asks for more than MAX_DELAY_MS, the request is not retried; the error is
 *   reported instead of retrying earlier than the server asked. An invalid Retry-After is ignored.
 * Waiting time before the final error is at most 1.5 s without Retry-After and at most 8 s (2 × 4 s) with it, plus
 * the time of the three attempts themselves.
 */
export const RETRY_POLICY = {
  methods: ['GET'],
  statuses: [0, 408, 429, 502, 503, 504],
  maxRetries: 2,
  baseDelayMs: 500,
  maxDelayMs: 4000,
} as const;

/**
 * Retries transient failures of GET requests. It sits innermost (last in withInterceptors), so it sees the raw
 * HttpErrorResponse of each attempt, before errorMappingInterceptor turns the final one into an ApiError.
 * The delay is an rxjs timer inside the request's own Observable: unsubscribing (switchMap superseding the request,
 * takeUntilDestroyed on destroy) cancels a pending attempt and a pending retry timer alike.
 */
export const retryInterceptor: HttpInterceptorFn = (req, next) => {
  if (!(RETRY_POLICY.methods as readonly string[]).includes(req.method.toUpperCase())) return next(req);

  return next(req).pipe(
    retry({
      count: RETRY_POLICY.maxRetries,
      delay: (error: unknown, retryCount: number) => {
        const wait = retryDelay(error, retryCount, Date.now());
        return wait === null ? throwError(() => error) : timer(wait);
      },
    }),
  );
};

/** Milliseconds to wait before retry number `retryCount` (1-based), or null when the error must not be retried. */
export function retryDelay(error: unknown, retryCount: number, now: number): number | null {
  if (!(error instanceof HttpErrorResponse)) return null;
  if (!(RETRY_POLICY.statuses as readonly number[]).includes(error.status)) return null;

  const backoff = Math.min(RETRY_POLICY.baseDelayMs * 2 ** (retryCount - 1), RETRY_POLICY.maxDelayMs);
  const retryAfter = parseRetryAfter(error.headers?.get('Retry-After') ?? null, now);
  if (retryAfter === null) return backoff;
  if (retryAfter > RETRY_POLICY.maxDelayMs) return null;
  return Math.max(backoff, retryAfter);
}

/**
 * Retry-After (RFC 9110 §10.2.3): delay-seconds (a non-negative integer) or an HTTP-date. Returns milliseconds from
 * `now` (0 for a date in the past), or null when absent or not valid.
 */
export function parseRetryAfter(value: string | null, now: number): number | null {
  if (value === null) return null;
  const trimmed = value.trim();
  if (/^\d+$/.test(trimmed)) return Number(trimmed) * 1000;
  // An HTTP-date always names a weekday and GMT; this rejects bare numbers with signs or decimals, "soon", etc.
  if (!/^[A-Za-z]{3},? .*GMT$/.test(trimmed)) return null;
  const date = Date.parse(trimmed);
  if (Number.isNaN(date)) return null;
  return Math.max(0, date - now);
}
