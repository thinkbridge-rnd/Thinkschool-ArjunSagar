import { HttpErrorResponse } from '@angular/common/http';

/**
 * What went wrong, as the UI needs to know it. Derived only from the HTTP status (and, for 400/422, whether usable
 * field errors were sent); the server's title, detail, type, traceId and raw body are never carried along.
 */
export type ApiErrorKind =
  | 'network' // status 0: no response (offline, DNS, CORS, connection refused)
  | 'validation' // 400/422 with at least one field error
  | 'badRequest' // 400/422 without usable field errors (e.g. a malformed body)
  | 'unauthorized' // 401
  | 'forbidden' // 403
  | 'notFound' // 404
  | 'unavailable' // 408, 429, 502, 503, 504: transient; GETs were already retried
  | 'server' // any other 5xx
  | 'invalidResponse' // 2xx whose body could not be parsed
  | 'http'; // any other status

/**
 * The typed error every HttpClient call of this app fails with (see errorMappingInterceptor).
 * `message` is a friendly, generic sentence that is safe to show; components may replace it with their own wording.
 */
export class ApiError extends Error {
  override readonly name = 'ApiError';

  constructor(
    readonly kind: ApiErrorKind,
    /** HTTP status; 0 when no response arrived. */
    readonly status: number,
    /** Field name (as sent by the server) to its messages; only string messages of a ValidationProblemDetails. */
    readonly fieldErrors: ReadonlyMap<string, readonly string[]>,
    /**
     * The sign-in session whose token authorized the failed request (see AuthService.session), or null when the
     * request carried no token of ours (public request, signed out, or an Authorization header set by the caller).
     */
    readonly session: number | null,
    message: string,
  ) {
    super(message);
  }

  /** Messages for one field; the field name is matched case-insensitively (`author`, `Author`). */
  messagesFor(field: string): readonly string[] {
    const wanted = field.toLowerCase();
    const messages: string[] = [];
    for (const [name, values] of this.fieldErrors) {
      if (name.toLowerCase() === wanted) messages.push(...values);
    }
    return messages;
  }
}

/** Converts whatever HttpClient failed with into an ApiError, without trusting the error body's shape. */
export function toApiError(error: unknown, session: number | null): ApiError {
  if (error instanceof ApiError) return error;
  if (!(error instanceof HttpErrorResponse)) {
    // Not an HTTP response at all (a failure before or instead of the request): treat it as no response.
    return new ApiError('network', 0, new Map(), session, NETWORK_MESSAGE);
  }

  const status = error.status;
  if (status === 0) return new ApiError('network', 0, new Map(), session, NETWORK_MESSAGE);
  if (status >= 200 && status < 300) {
    return new ApiError('invalidResponse', status, new Map(), session, 'The Quotes API sent a response that could not be read.');
  }

  const fieldErrors = status === 400 || status === 422 ? readFieldErrors(error.error) : new Map<string, string[]>();
  return new ApiError(kindOf(status, fieldErrors.size > 0), status, fieldErrors, session, httpMessage(status));
}

const NETWORK_MESSAGE = 'The Quotes API could not be reached.';

function httpMessage(status: number): string {
  return `The Quotes API responded with an error (HTTP ${status}).`;
}

function kindOf(status: number, hasFieldErrors: boolean): ApiErrorKind {
  switch (status) {
    case 400:
    case 422:
      return hasFieldErrors ? 'validation' : 'badRequest';
    case 401:
      return 'unauthorized';
    case 403:
      return 'forbidden';
    case 404:
      return 'notFound';
    case 408:
    case 429:
    case 502:
    case 503:
    case 504:
      return 'unavailable';
    default:
      return status >= 500 && status < 600 ? 'server' : 'http';
  }
}

/**
 * `errors` of an ASP.NET (Validation)ProblemDetails: `{ errors: { author: ["…"], text: ["…"] } }`. Anything else
 * (a string or HTML body, null, an array, non-string messages) yields no field errors. A Map, so a key such as
 * `__proto__` is just data.
 */
function readFieldErrors(body: unknown): Map<string, string[]> {
  const result = new Map<string, string[]>();
  if (!isPlainObject(body)) return result;
  const errors = body['errors'];
  if (!isPlainObject(errors)) return result;

  for (const [name, value] of Object.entries(errors)) {
    if (!Array.isArray(value)) continue;
    const messages = value.filter((m): m is string => typeof m === 'string' && m.trim() !== '');
    if (messages.length > 0) result.set(name, messages);
  }
  return result;
}

function isPlainObject(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value);
}
