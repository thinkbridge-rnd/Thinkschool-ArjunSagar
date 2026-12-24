// Characterization test: pins the Quotes API contract the Angular client depends on, against the REAL QuotesApi.
// It must run against an isolated, freshly migrated database (run-contract.sh creates one per run). The suite's
// `before` hook checks that the quote list is empty BEFORE it signs in or writes anything; on any other database it
// throws, and node:test then runs none of the tests, so nothing is ever created in a database that is not the test's
// own. (Safety correction after independent review, finding R2: this check used to be an ordinary first test, which
// let the writing tests run even when it failed. The original is kept in docs/day15-task1/02-characterization.)
//
// Environment: QUOTES_API_URL, QUOTES_WRITER_EMAIL, QUOTES_WRITER_PASSWORD (a writer with quotes.write).
// Optional: CONTRACT_TRANSCRIPT, a file path that receives the redacted request/response transcript.
// Built-in node:test and fetch only (Node 24); no dependencies.
import { after, before, describe, test } from 'node:test';
import assert from 'node:assert/strict';
import { writeFileSync } from 'node:fs';

const BASE = requiredEnv('QUOTES_API_URL').replace(/\/$/, '');
const WRITER_EMAIL = requiredEnv('QUOTES_WRITER_EMAIL');
const WRITER_PASSWORD = requiredEnv('QUOTES_WRITER_PASSWORD');

const PROBLEM_JSON = 'application/problem+json';
const JSON_TYPE = /^application\/json(;|$)/;
const TRACE_ID = /^00-[0-9a-f]{32}-[0-9a-f]{16}-0[0-3]$/;
const transcript = [];
let writerToken;

function requiredEnv(name) {
  const value = process.env[name];
  if (!value) throw new Error(`${name} must be set (see run-contract.sh).`);
  return value;
}

/** One HTTP exchange; the transcript keeps no token, password or varying trace id. */
async function call(label, method, path, { token, body, rawBody } = {}) {
  const headers = {};
  if (token !== undefined) headers.authorization = `Bearer ${token}`;
  if (body !== undefined || rawBody !== undefined) headers['content-type'] = 'application/json';
  const response = await fetch(BASE + path, {
    method,
    headers,
    body: rawBody ?? (body === undefined ? undefined : JSON.stringify(body)),
  });
  const text = await response.text();
  let json;
  try {
    json = text ? JSON.parse(text) : undefined;
  } catch {
    json = undefined;
  }
  const result = {
    status: response.status,
    contentType: response.headers.get('content-type'),
    wwwAuthenticate: response.headers.get('www-authenticate'),
    location: response.headers.get('location'),
    text,
    json,
  };
  transcript.push({
    label,
    request: {
      method,
      path,
      authorization: token === undefined ? null : token === writerToken ? 'Bearer <writer access token>' : `Bearer ${token}`,
      body: body && 'password' in body ? { ...body, password: '<redacted>' } : (body ?? rawBody ?? null),
    },
    response: {
      status: result.status,
      contentType: result.contentType,
      wwwAuthenticate: result.wwwAuthenticate,
      location: result.location,
      body: redact(json ?? text),
    },
  });
  return result;
}

function redact(value) {
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') {
    return Object.fromEntries(
      Object.entries(value).map(([k, v]) => {
        if (k === 'access_token' || k === 'refresh_token') return [k, '<redacted>'];
        if (k === 'traceId') return [k, '<traceId>'];
        return [k, redact(v)];
      }),
    );
  }
  return value;
}

/** Common ProblemDetails shape; the field-level `errors` object is checked separately. */
function assertProblem(res, status, title) {
  assert.equal(res.status, status);
  assert.equal(res.contentType, PROBLEM_JSON);
  assert.equal(typeof res.json, 'object');
  assert.equal(res.json.status, status);
  assert.equal(res.json.title, title);
  assert.match(res.json.type, /^https:\/\/tools\.ietf\.org\/html\/rfc9110#section-15\.\d+\.\d+$/);
  assert.match(res.json.traceId, TRACE_ID);
  assert.equal('detail' in res.json, false, 'no detail text is returned');
}

describe('Quotes API contract (characterization, real API, isolated database)', () => {
  before(async () => {
    // Prerequisite, before any sign-in or write: abort the whole suite unless the database is empty.
    const list = await call('list, empty database (prerequisite)', 'GET', '/api/quotes?page=1&size=10');
    if (list.status !== 200 || !Array.isArray(list.json) || list.json.length !== 0) {
      throw new Error(
        `Aborted before any write: ${BASE} does not have an empty, isolated database (GET /api/quotes returned ` +
          `${list.status} with ${Array.isArray(list.json) ? list.json.length + ' quote(s)' : 'a non-array body'}). ` +
          'Run scripts/contract/run-contract.sh, which creates a fresh database.',
      );
    }

    const res = await call('login (writer)', 'POST', '/api/auth/login', {
      body: { email: WRITER_EMAIL, password: WRITER_PASSWORD },
    });
    assert.equal(res.status, 200, 'writer login must succeed');
    assert.equal(typeof res.json.access_token, 'string');
    writerToken = res.json.access_token;
  });

  after(() => {
    if (process.env.CONTRACT_TRANSCRIPT) {
      writeFileSync(process.env.CONTRACT_TRANSCRIPT, JSON.stringify(transcript, null, 2) + '\n');
    }
  });

  let created;

  test('GET /api/quotes on the fresh database: 200, JSON, []', () => {
    const res = transcript.find((t) => t.label === 'list, empty database (prerequisite)').response;
    assert.equal(res.status, 200);
    assert.match(res.contentType, JSON_TYPE);
    assert.deepEqual(res.body, []);
  });

  test('POST /api/quotes with a writer token: 201, trimmed { id, author, text } and a Location header', async () => {
    const res = await call('create a quote', 'POST', '/api/quotes', {
      token: writerToken,
      body: { author: '  Contract Author  ', text: ' Contract text. ' },
    });
    assert.equal(res.status, 201);
    assert.match(res.contentType, JSON_TYPE);
    assert.deepEqual(Object.keys(res.json).sort(), ['author', 'id', 'text']);
    assert.ok(Number.isInteger(res.json.id) && res.json.id > 0);
    assert.equal(res.json.author, 'Contract Author');
    assert.equal(res.json.text, 'Contract text.');
    assert.equal(res.location, `/api/quotes/${res.json.id}`);
    created = res.json;
  });

  test('GET /api/quotes?page=1&size=10: 200 with a bare array of { id, author, text } containing the created quote', async () => {
    const res = await call('list page 1, size 10', 'GET', '/api/quotes?page=1&size=10');
    assert.equal(res.status, 200);
    assert.match(res.contentType, JSON_TYPE);
    assert.ok(Array.isArray(res.json), 'a bare JSON array, no envelope');
    for (const item of res.json) {
      assert.deepEqual(Object.keys(item).sort(), ['author', 'id', 'text']);
      assert.equal(typeof item.id, 'number');
      assert.equal(typeof item.author, 'string');
      assert.equal(typeof item.text, 'string');
    }
    assert.deepEqual(res.json, [created]);
  });

  test('GET /api/quotes/{id}: 200 with the same three fields', async () => {
    const res = await call('get one quote', 'GET', `/api/quotes/${created.id}`);
    assert.equal(res.status, 200);
    assert.deepEqual(res.json, created);
  });

  test('POST /api/quotes with invalid author/text and a writer token: 400 ValidationProblemDetails', async () => {
    const res = await call('create, invalid author and text', 'POST', '/api/quotes', {
      token: writerToken,
      body: { author: '   ', text: 'x'.repeat(1001) },
    });
    assertProblem(res, 400, 'One or more validation errors occurred.');
    assert.equal(res.json.type, 'https://tools.ietf.org/html/rfc9110#section-15.5.1');
    assert.deepEqual(Object.keys(res.json).sort(), ['errors', 'status', 'title', 'traceId', 'type']);
    // camelCase field keys and the exact messages the client shows next to each field.
    assert.deepEqual(res.json.errors, {
      author: ['Author is required.'],
      text: ['Text must be at most 1000 characters.'],
    });
  });

  test('GET /api/quotes?page=1&size=0 (public): 400 ValidationProblemDetails for size', async () => {
    const res = await call('list, size 0', 'GET', '/api/quotes?page=1&size=0');
    assertProblem(res, 400, 'One or more validation errors occurred.');
    assert.deepEqual(res.json.errors, { size: ['Size must be between 1 and 100.'] });
  });

  test('POST /api/quotes with a malformed JSON body: 400 ProblemDetails with no errors object', async () => {
    const res = await call('create, malformed JSON body', 'POST', '/api/quotes', {
      token: writerToken,
      rawBody: '{"author":',
    });
    assertProblem(res, 400, 'Bad Request');
    assert.equal('errors' in res.json, false);
    // Observed: the type link names RFC 9110 section 15.6.1 (500) although the status is 400.
    assert.equal(res.json.type, 'https://tools.ietf.org/html/rfc9110#section-15.6.1');
  });

  test('GET /api/quotes/{missing id}: 404 ProblemDetails', async () => {
    const res = await call('get a missing quote', 'GET', `/api/quotes/${created.id + 1000}`);
    assertProblem(res, 404, 'Not Found');
    assert.equal(res.json.type, 'https://tools.ietf.org/html/rfc9110#section-15.5.5');
  });

  test('POST /api/quotes without a token: 401 ProblemDetails, WWW-Authenticate: Bearer', async () => {
    const res = await call('create, no token', 'POST', '/api/quotes', { body: { author: 'A', text: 'T' } });
    assertProblem(res, 401, 'Unauthorized');
    assert.equal(res.wwwAuthenticate, 'Bearer');
  });

  test('POST /api/quotes with an invalid token: 401 ProblemDetails, WWW-Authenticate: Bearer error="invalid_token"', async () => {
    const res = await call('create, invalid token', 'POST', '/api/quotes', {
      token: 'not-a-jwt',
      body: { author: 'A', text: 'T' },
    });
    assertProblem(res, 401, 'Unauthorized');
    assert.equal(res.wwwAuthenticate, 'Bearer error="invalid_token"');
  });

  test('POST /api/auth/login with a wrong password: 401 ProblemDetails', async () => {
    const res = await call('login, wrong password', 'POST', '/api/auth/login', {
      body: { email: WRITER_EMAIL, password: 'wrong-password' },
    });
    assertProblem(res, 401, 'Invalid email or password.');
  });

  test('GET /api/quotes is public: no token needed, and an invalid token does not change the 200', async () => {
    const res = await call('list, invalid token on a public GET', 'GET', '/api/quotes?page=1&size=10', {
      token: 'not-a-jwt',
    });
    assert.equal(res.status, 200);
    assert.deepEqual(res.json, [created]);
  });

  test('a page past the end is 200 with []', async () => {
    const res = await call('list page 2, size 10', 'GET', '/api/quotes?page=2&size=10');
    assert.equal(res.status, 200);
    assert.deepEqual(res.json, []);
  });
});
