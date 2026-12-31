// 25 quotes; quote 4 is then soft-deleted; quote 5 has a 200-character author and 1000-character text.
const api = `${process.env.BASE_URL}/api`;
const json = { 'content-type': 'application/json' };
const login = await fetch(`${api}/auth/login`, {
  method: 'POST', headers: json, body: JSON.stringify({ email: process.env.QUOTES_EMAIL, password: process.env.QUOTES_PASSWORD }),
});
const headers = { ...json, authorization: `Bearer ${(await login.json()).access_token}` };
const authors = ['Ada Lovelace', 'Grace Hopper', 'Alan Turing', 'Katherine Johnson', 'Edsger Dijkstra'];
for (let n = 1; n <= 25; n++) {
  const quote = n === 5 ? { author: 'a'.repeat(200), text: 'b'.repeat(1000) }
    : { author: authors[n % 5], text: `Sample quote number ${n}, written only to exercise routing between the list and the detail panel.` };
  const r = await fetch(`${api}/quotes`, { method: 'POST', headers, body: JSON.stringify(quote) });
  const { id } = await r.json();
  if (r.status !== 201 || id !== n) throw new Error(`seeding quote ${n}: HTTP ${r.status}, id ${id}`);
}
const deleted = await fetch(`${api}/quotes/4`, { method: 'DELETE', headers });
if (deleted.status !== 204) throw new Error(`soft delete: HTTP ${deleted.status}`);
