#!/usr/bin/env node
// Serves the production build (dist/QuotesWeb/browser) with an index.html fallback for app URLs and proxies /api to the API.
// Usage: node scripts/routing/serve-dist.mjs [port]      Env: API_URL (default http://localhost:5193), DIST
import { createReadStream, existsSync, statSync } from 'node:fs';
import { createServer, request } from 'node:http';
import { dirname, extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';

const port = Number(process.argv[2] ?? 4300);
const api = new URL(process.env.API_URL ?? 'http://localhost:5193');
const root = process.env.DIST ?? join(dirname(fileURLToPath(import.meta.url)), '../../dist/QuotesWeb/browser');
const types = { '.js': 'text/javascript', '.css': 'text/css', '.html': 'text/html', '.ico': 'image/x-icon' };

createServer((req, res) => {
  if (req.url.startsWith('/api/')) {
    const upstream = request(
      { host: api.hostname, port: api.port, path: req.url, method: req.method, headers: { ...req.headers, host: api.host } },
      (r) => { res.writeHead(r.statusCode, r.headers); r.pipe(res); },
    );
    upstream.on('error', () => res.writeHead(502).end());
    res.on('close', () => upstream.destroy());
    return void req.pipe(upstream);
  }
  let path;
  try { path = normalize(decodeURIComponent(new URL(req.url, 'http://x').pathname)); } catch { return void res.writeHead(400).end(); }
  const file = join(root, path);
  const found = file.startsWith(root) && existsSync(file) && statSync(file).isFile();
  if (!found && /\.(js|css|ico)$/.test(path)) return void res.writeHead(404).end(); // a missing chunk is not the app
  const served = found ? file : join(root, 'index.html');
  res.writeHead(200, { 'content-type': types[extname(served)] ?? 'application/octet-stream', 'cache-control': 'no-store' });
  createReadStream(served).pipe(res);
}).listen(port, '127.0.0.1', () => console.log(`production build on http://localhost:${port} (API ${api.origin})`));
