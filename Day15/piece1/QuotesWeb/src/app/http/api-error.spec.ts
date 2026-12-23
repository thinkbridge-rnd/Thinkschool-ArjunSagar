import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ApiError, toApiError } from './api-error';
import { provideApiHttp } from './provide-api-http';

/** Bodies exactly as the real QuotesApi returned them (docs/day15-task1/02-characterization). */
const validationProblem = {
  type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
  title: 'One or more validation errors occurred.',
  status: 400,
  errors: { author: ['Author is required.'], text: ['Text must be at most 1000 characters.'] },
  traceId: '00-083369ad41376c0d62facf907eee7270-8e0f7a1703e3c8e9-03',
};
const malformedJsonProblem = {
  type: 'https://tools.ietf.org/html/rfc9110#section-15.6.1',
  title: 'Bad Request',
  status: 400,
  traceId: '00-58b0b810290c9b6e5a485decc65c8d96-51041c102bce1dba-03',
};
const notFoundProblem = {
  type: 'https://tools.ietf.org/html/rfc9110#section-15.5.5',
  title: 'Not Found',
  status: 404,
  traceId: '00-75174138b098fd40ff1591a5261c3a70-86984381d62c54b4-03',
};

/** Sends one POST (never retried) through the app's interceptor chain and returns what it failed with. */
function failWith(body: Parameters<TestRequest["flush"]>[0], status: number): ApiError {
  TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
  let error: unknown;
  TestBed.inject(HttpClient).post('/api/quotes', {}).subscribe({ error: (e: unknown) => (error = e) });
  TestBed.inject(HttpTestingController).expectOne('/api/quotes').flush(body, { status, statusText: 'x' });
  expect(error).toBeInstanceOf(ApiError);
  return error as ApiError;
}

/** Nothing the server sent besides the status and field messages survives: no title, type, traceId or raw body. */
function expectNoServerDetails(error: ApiError, ...secrets: string[]) {
  const visible = JSON.stringify({ ...error, message: error.message, fields: [...error.fieldErrors] });
  for (const secret of secrets) expect(visible).not.toContain(secret);
  expect('error' in error).toBe(false);
  expect('headers' in error).toBe(false);
  expect('url' in error).toBe(false);
}

describe('ApiError mapping', () => {
  it('keeps the status and the actual author/text messages of a ValidationProblemDetails', () => {
    const error = failWith(validationProblem, 400);
    expect(error).toMatchObject({ kind: 'validation', status: 400, session: null });
    expect(error.messagesFor('author')).toEqual(['Author is required.']);
    expect(error.messagesFor('Text')).toEqual(['Text must be at most 1000 characters.']);
    expect(error.message).toBe('The Quotes API responded with an error (HTTP 400).');
    expectNoServerDetails(error, validationProblem.title, validationProblem.traceId, 'rfc9110');
  });

  it('maps a ProblemDetails without errors (malformed JSON body) to badRequest with no field errors', () => {
    const error = failWith(malformedJsonProblem, 400);
    expect(error).toMatchObject({ kind: 'badRequest', status: 400 });
    expect(error.fieldErrors.size).toBe(0);
    expectNoServerDetails(error, malformedJsonProblem.traceId, 'rfc9110');
  });

  it('maps a 404 ProblemDetails to notFound', () => {
    const error = failWith(notFoundProblem, 404);
    expect(error).toMatchObject({ kind: 'notFound', status: 404 });
    expectNoServerDetails(error, notFoundProblem.traceId);
  });

  it.each([
    [401, 'unauthorized'],
    [403, 'forbidden'],
    [409, 'http'],
    [500, 'server'],
  ])('maps status %i to %s with a generic message', (status, kind) => {
    const error = failWith({ title: 'Secret: stack trace at Db.cs:12', detail: 'SqlException ...' }, status);
    expect(error).toMatchObject({ kind, status, message: `The Quotes API responded with an error (HTTP ${status}).` });
    expectNoServerDetails(error, 'Secret', 'SqlException', 'Db.cs');
  });

  it.each([
    ['an empty body', null],
    ['an empty string', ''],
    ['a plain-text body', 'Bad Request'],
    ['an HTML error page (e.g. from a proxy)', '<html><body>Bad gateway at 10.0.0.5</body></html>'],
    ['an array', [{ errors: { author: ['x'] } }]],
    ['errors that is not an object', { errors: 'author is required' }],
    ['errors whose values are not string arrays', { errors: { author: 'x', text: [1, null, {}] } }],
    ['blank messages', { errors: { author: ['', '   '] } }],
  ])('a 400 with %s has no field errors and does not throw', (_, body) => {
    const error = failWith(body, 400);
    expect(error).toMatchObject({ kind: 'badRequest', status: 400 });
    expect(error.fieldErrors.size).toBe(0);
    expect(error.messagesFor('author')).toEqual([]);
  });

  it('keeps only string messages, and a __proto__ key is plain data', () => {
    const body = JSON.parse('{"errors":{"__proto__":["polluted"],"author":["Ok.",5]}}');
    const error = failWith(body, 400);
    expect(error.messagesFor('author')).toEqual(['Ok.']);
    expect(error.messagesFor('__proto__')).toEqual(['polluted']);
    expect(Object.getPrototypeOf(error.fieldErrors)).toBe(Map.prototype);
    expect([...error.fieldErrors.keys()].sort()).toEqual(['__proto__', 'author']);
  });

  it('maps no response (status 0) to network', () => {
    TestBed.configureTestingModule({ providers: [provideApiHttp(), provideHttpClientTesting()] });
    let error: unknown;
    TestBed.inject(HttpClient).post('/api/quotes', {}).subscribe({ error: (e: unknown) => (error = e) });
    TestBed.inject(HttpTestingController).expectOne('/api/quotes').error(new ProgressEvent('error'));
    expect(error).toMatchObject({ kind: 'network', status: 0, message: 'The Quotes API could not be reached.' });
  });

  it('maps a 2xx whose body could not be parsed to invalidResponse, and anything else to network', () => {
    const parseFailure = new HttpErrorResponse({ status: 200, error: { error: new SyntaxError('x'), text: '<html>' } });
    expect(toApiError(parseFailure, null)).toMatchObject({ kind: 'invalidResponse', status: 200 });
    expect(toApiError(new TypeError('boom'), 3)).toMatchObject({ kind: 'network', status: 0, session: 3 });
  });
});
