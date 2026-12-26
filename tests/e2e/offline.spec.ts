import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { Server } from 'node:https';
import { AddressInfo } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, row, test } from './fixtures';
import { BUILT_APP, startServer } from './serve.mjs';

test.use({ serviceWorkers: 'allow' });

test('the service worker keeps the app itself, never anything from the API', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/companies');
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.reload(); // from here on the worker serves the page
  await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
  await row(page, 'Blue Lantern Plumbing').getByRole('link', { name: 'Blue Lantern Plumbing', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Blue Lantern Plumbing', level: 1 })).toBeVisible();

  const cached = await page.evaluate(async () => {
    const urls: string[] = [];
    let text = '';
    for (const name of await caches.keys()) {
      const cache = await caches.open(name);
      for (const request of await cache.keys()) {
        urls.push(new URL(request.url).pathname);
        text += await (await cache.match(request))!.text();
      }
    }
    return { urls, leaks: text.includes('Blue Lantern') || text.includes('eyJhbGci') };
  });
  expect(cached.urls).toContain('/index.html');
  expect(cached.urls.filter((u) => u.includes('/api/') || u.includes('health'))).toEqual([]);
  expect(cached.leaks).toBe(false);
});

test('a new version offers to reload', async ({ page }) => {
  // A server and a copy of the app of its own, so "deploying" disturbs no other test.
  const root = mkdtempSync(join(tmpdir(), 'bd-e2e-app-'));
  cpSync(BUILT_APP, root, { recursive: true });
  const server: Server = await startServer({ root, port: 0, api: process.env['BD_E2E_API'] });
  try {
    const url = `https://localhost:${(server.address() as AddressInfo).port}/sign-in`;
    await page.goto(url);
    await page.evaluate(() => navigator.serviceWorker.ready);
    await page.reload();
    await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);

    const index = readFileSync(join(root, 'index.html'), 'utf8').replace('<noscript>', '<!-- newer --><noscript>');
    writeFileSync(join(root, 'index.html'), index);
    const manifest = JSON.parse(readFileSync(join(root, 'ngsw.json'), 'utf8'));
    manifest.timestamp++;
    manifest.hashTable['/index.html'] = createHash('sha1').update(index).digest('hex');
    writeFileSync(join(root, 'ngsw.json'), JSON.stringify(manifest));

    await page.reload();
    await expect(page.getByText('A new version is ready.')).toBeVisible({ timeout: 15_000 });
    await page.getByRole('button', { name: 'Reload' }).click();
    await expect.poll(() => page.evaluate(() => document.documentElement.innerHTML.includes('<!-- newer -->')).catch(() => false)).toBe(true);
    await expect(page.getByText('A new version is ready.')).toHaveCount(0);
  } finally {
    server.closeAllConnections();
    server.close();
    rmSync(root, { recursive: true, force: true });
  }
});
