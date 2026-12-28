import { createHash } from 'node:crypto';
import { existsSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { Page } from '@playwright/test';
import { PASSWORD, expect, newEmail, openMenu, row, test } from './fixtures';

// The published folder in Production mode, with the service worker on: what a person gets from a real server.
test.use({ serviceWorkers: 'allow', actionTimeout: 10_000 });
const SITE = process.env['BD_E2E_SITE']!;

const register = async (page: Page, email: string): Promise<void> => {
  await page.goto('/register');
  await page.getByLabel('Your name').fill('Pat Owner');
  await page.getByLabel('Business name').fill('Pat & Co');
  await page.getByLabel('Email').fill(email);
  await page.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await page.getByRole('button', { name: 'Create account' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Skip' }).click();
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();
};

/** From here on the service worker answers for the page. */
const installed = async (page: Page): Promise<void> => {
  await page.evaluate(() => navigator.serviceWorker.ready);
  await page.reload();
  await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
};

test('an account, a company, an inner page loaded again, a teammate, signing out, and no connection', async ({ page, guest, watch, context }) => {
  test.setTimeout(90_000);
  const email = newEmail();
  await register(page, email);

  await page.goto('/companies');
  await page.getByRole('button', { name: 'New company' }).first().click();
  const form = page.getByRole('dialog');
  await form.getByLabel(/^Company name/).fill('Cobblewick Roofing');
  await form.getByRole('button', { name: /^(Save|Add|Create)/ }).first().click();
  await expect(page.getByRole('link', { name: 'Cobblewick Roofing' }).or(page.getByRole('heading', { name: 'Cobblewick Roofing' })).first()).toBeVisible();

  // An inner page, by its own address: loaded again, first from the server and then by the installed app.
  await page.goto('/companies');
  await row(page, 'Cobblewick Roofing').getByRole('link', { name: 'Cobblewick Roofing', exact: true }).click();
  await expect(page).toHaveURL(/\/companies\/[0-9a-f-]{36}$/);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Cobblewick Roofing', level: 1 })).toBeVisible();
  await installed(page);
  await expect(page.getByRole('heading', { name: 'Cobblewick Roofing', level: 1 })).toBeVisible();

  // A teammate, with the link, in a browser of their own.
  await page.goto('/team');
  await page.getByRole('button', { name: 'Invite somebody' }).click();
  await page.getByRole('dialog').getByLabel(/^Their email/).fill(newEmail());
  await page.getByRole('dialog').getByRole('button', { name: 'Make the link' }).click();
  const address = await page.getByRole('dialog').getByLabel('Link', { exact: true }).inputValue();
  expect(new URL(address).origin).toBe(process.env['BD_E2E_ORIGIN']);
  await page.getByRole('dialog').getByRole('button', { name: 'I have it' }).click();
  await guest.goto(address);
  await guest.getByLabel('Your name').fill('Ana');
  await guest.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await guest.getByRole('button', { name: 'Join', exact: true }).click();
  await guest.getByRole('dialog').getByRole('button', { name: 'Skip' }).click();
  await guest.goto('/companies');
  await expect(row(guest, 'Cobblewick Roofing')).toBeVisible();

  // No connection: the installed app opens and says so. With the connection back, it goes on.
  watch.expect(504, /\/api\//); // the service worker's own answer
  await context.setOffline(true);
  await page.goto('/companies');
  await expect(page.getByRole('heading', { name: "Can't reach the server" })).toBeVisible();
  await context.setOffline(false);
  await page.getByRole('button', { name: 'Try again' }).click();
  await expect(row(page, 'Cobblewick Roofing')).toBeVisible();

  await openMenu(page);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.goto('/companies');
  await expect(page).toHaveURL(/\/sign-in\?returnUrl=%2Fcompanies$/);
  await page.getByLabel('Email').fill(email);
  await page.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(row(page, 'Cobblewick Roofing')).toBeVisible();
});

test('it is a server: https, its headers, its answers, and a log without anything private', async ({ page, request }) => {
  const plain = process.env['BD_E2E_API']!;
  const sent = await request.get(`${plain}/companies`, { maxRedirects: 0 });
  expect([sent.status(), sent.headers()['location']]).toEqual([307, `${process.env['BD_E2E_ORIGIN']}/companies`]);

  const index = await request.get('/companies');
  expect(index.headers()['cache-control']).toBe('no-cache, no-transform');
  expect(index.headers()['content-security-policy']).toContain("default-src 'none'");
  const script = /src="(main-[^"]+\.js)"/.exec(await index.text())![1];
  expect((await request.get(`/${script}`)).headers()['cache-control']).toContain('immutable');
  for (const path of ['/api/v1/nothing', '/web.config', '/logs/readme.txt', '/BragaDesk.API.dll']) {
    const answer = await request.get(path);
    expect([path, answer.status(), answer.headers()['cache-control']]).toEqual([path, 404, 'no-store']);
    expect((await answer.json()).code).toBe('not_found');
  }

  const email = newEmail();
  await register(page, email);
  const logs = join(SITE, 'logs');
  expect(existsSync(join(logs, 'start-problem.txt'))).toBe(false);
  const text = readdirSync(logs).filter((f) => f.startsWith('log-')).map((f) => readFileSync(join(logs, f), 'utf8')).join('\n');
  expect(text).toContain('BragaDesk 0.');
  expect(text).not.toContain(email);
  expect(text).not.toMatch(/ (Error|Critical) /);
});

test('an update reaches somebody who has the app installed', async ({ page }) => {
  await page.goto('/sign-in');
  await installed(page);

  // As after an upload: another page, and the list of files that goes with it.
  const site = join(SITE, 'wwwroot');
  const mark = `<!-- newer ${crypto.randomUUID()} -->`;
  const index = readFileSync(join(site, 'index.html'), 'utf8').replace('</body>', `${mark}</body>`);
  const manifest = JSON.parse(readFileSync(join(site, 'ngsw.json'), 'utf8'));
  manifest.timestamp++;
  manifest.hashTable['/index.html'] = createHash('sha1').update(index).digest('hex');
  writeFileSync(join(site, 'index.html'), index);
  writeFileSync(join(site, 'ngsw.json'), JSON.stringify(manifest));

  await page.reload();
  await expect(page.getByText('A new version is ready.')).toBeVisible({ timeout: 15_000 });
  await page.getByRole('button', { name: 'Reload' }).click();
  await expect.poll(() => page.evaluate((m) => document.documentElement.innerHTML.includes(m), mark).catch(() => false)).toBe(true);
});
