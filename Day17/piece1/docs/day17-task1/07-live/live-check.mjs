// Live checks of the deployed API, directly (as curl/Postman would) and through the gateway. Prints statuses only, never tokens.
// usage: API=https://… GATEWAY=https://… SITE=https://… node live-check.mjs     (demo password: macOS Keychain, item "quotes-demo")
import { execFileSync } from 'node:child_process';
const { API, GATEWAY, SITE } = process.env;
const email = 'demo@quotes.example';
const password = execFileSync('security', ['find-generic-password', '-a', email, '-s', 'quotes-demo', '-w'], { encoding: 'utf8' }).trim();
let failed = 0;
async function call(what, expected, base, method, path, { token, body, headers = {} } = {}) {
  const r = await fetch(base + path, { method, headers: { ...(token && { authorization: `Bearer ${token}` }), ...(body && { 'content-type': 'application/json' }), ...headers }, body: body && JSON.stringify(body) });
  const text = await r.text();
  if (r.status !== expected) failed++;
  console.log(r.status === expected ? 'ok  ' : 'FAIL', `${r.status} ${method} ${path}`.padEnd(48), what);
  return { headers: r.headers, body: text && r.headers.get('content-type')?.includes('json') ? JSON.parse(text) : text };
}
console.log('--- direct, without a valid credential');
await call('health stays open', 200, API, 'GET', '/health');
await call('no token', 401, API, 'GET', '/api/quotes');
await call('no token', 401, API, 'GET', '/api/collections/1');
await call('invalid user token', 401, API, 'GET', '/api/quotes', { token: 'invalid' });
await call('forged gateway token', 401, API, 'GET', '/api/quotes', { headers: { 'X-Gateway-Authorization': 'Bearer forged' } });
await call('wrong password', 401, API, 'POST', '/api/auth/login', { body: { email, password: 'wrong' } });
console.log('--- direct, signed in');
const session = (await call('sign in', 200, API, 'POST', '/api/auth/login', { body: { email, password } })).body;
let token = session.access_token;
await call('valid user token cannot rescue a forged gateway token', 401, API, 'GET', '/api/quotes', { token, headers: { 'X-Gateway-Authorization': 'Bearer forged' } });
await call('list', 200, API, 'GET', '/api/quotes?page=1&size=10', { token });
await call('invalid page size', 400, API, 'GET', '/api/quotes?size=101', { token });
const quote = (await call('create', 201, API, 'POST', '/api/quotes', { token, body: { author: 'Live check', text: 'Direct client' } })).body;
await call('read', 200, API, 'GET', `/api/quotes/${quote.id}`, { token });
const collection = (await call('create collection', 201, API, 'POST', '/api/collections', { token, body: { name: 'Live check' } })).body;
await call('add item', 200, API, 'POST', `/api/collections/${collection.id}/items`, { token, body: { quoteId: quote.id } });
await call('collection details', 200, API, 'GET', `/api/collections/${collection.id}/details`, { token });
await call('remove item', 204, API, 'DELETE', `/api/collections/${collection.id}/items/${quote.id}`, { token });
await call('delete own quote', 204, API, 'DELETE', `/api/quotes/${quote.id}`, { token });
await call('deleted quote is gone', 404, API, 'GET', `/api/quotes/${quote.id}`, { token });
const next = (await call('refresh', 200, API, 'POST', '/api/auth/refresh', { body: { refresh_token: session.refresh_token } })).body;
await call('sign out', 204, API, 'POST', '/api/auth/logout', { body: { refresh_token: next.refresh_token } });
await call('refresh after sign-out', 401, API, 'POST', '/api/auth/refresh', { body: { refresh_token: next.refresh_token } });
console.log('--- through the gateway (Managed Identity)');
const list = await call('public list, page 2', 200, GATEWAY, 'GET', '/api/quotes?page=2&size=10', { headers: { origin: SITE } });
if (list.body.length < 2 || list.headers.get('access-control-allow-origin') !== SITE) { failed++; console.log('FAIL page 2 or CORS'); }
await call('detail', 200, GATEWAY, 'GET', '/api/quotes/3');
await call('create without a user', 401, GATEWAY, 'POST', '/api/quotes', { body: { author: 'A', text: 'T' } });
token = (await call('sign in', 200, GATEWAY, 'POST', '/api/auth/login', { body: { email, password } })).body.access_token;
await call('validation errors', 400, GATEWAY, 'POST', '/api/quotes', { token, body: { author: '', text: '' } });
await call('not forwarded: delete', 405, GATEWAY, 'DELETE', '/api/quotes/1', { token });
await call('not forwarded: collections', 404, GATEWAY, 'GET', '/api/collections/1', { token });
console.log(failed ? `${failed} FAILED` : 'ALL PASSED');
process.exitCode = failed ? 1 : 0;
