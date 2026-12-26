// Serves the built PWA over https and passes /api on to the API, for the Playwright tests. Only Node itself, no packages.
import { createReadStream, existsSync, readFileSync, statSync } from 'node:fs';
import { request } from 'node:http';
import { createServer } from 'node:https';
import { extname, join, normalize } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = (path) => fileURLToPath(new URL(path, import.meta.url));
export const BUILT_APP = here('../../src/BragaDesk.PWA/dist/bragadesk-pwa/browser');

const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.json': 'application/json',
  '.webmanifest': 'application/manifest+json', '.svg': 'image/svg+xml', '.png': 'image/png', '.woff2': 'font/woff2',
};

export function startServer({ root = BUILT_APP, port, api }) {
  const server = createServer({ cert: readFileSync(here('../../ssl/localhost.pem')), key: readFileSync(here('../../ssl/localhost-key.pem')) }, (req, res) => {
    if (req.url.startsWith('/api/')) {
      const upstream = request(new URL(req.url, api), { method: req.method, headers: req.headers }, (answer) => {
        res.writeHead(answer.statusCode, answer.headers);
        answer.pipe(res);
      });
      upstream.on('error', () => (res.headersSent ? res.destroy() : res.writeHead(502).end()));
      req.pipe(upstream);
      return;
    }
    const path = normalize(decodeURIComponent(new URL(req.url, 'https://localhost').pathname));
    let file = join(root, path);
    if (!file.startsWith(root) || !existsSync(file) || !statSync(file).isFile()) {
      if (extname(path)) return res.writeHead(404).end();
      file = join(root, 'index.html'); // a page of the app
    }
    res.writeHead(200, { 'Content-Type': TYPES[extname(file)] ?? 'application/octet-stream', 'Cache-Control': 'no-cache' });
    createReadStream(file).pipe(res);
  });
  return new Promise((resolve) => server.listen(port, 'localhost', () => resolve(server)));
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) {
  await startServer({ port: Number(new URL(process.env.BD_E2E_ORIGIN).port), api: process.env.BD_E2E_API });
}
