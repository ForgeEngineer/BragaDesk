import { Page } from '@playwright/test';
import { DEMO_PASSWORD, INSIDE, OUTSIDE, lookAround, main, openCompany, register, writeTo } from './demo';
import { card, expect, newEmail, openMenu, row, sql, test, uuid } from './fixtures';
import { checkAll, noSideways } from './looks';

// The public demo on the published folder, in Production: tools/e2e.ps1 -Demo
const GITHUB = /^https:\/\/github\.com\//;

/** Nobody can wait a day here: the time of this account is over, in the throwaway database. */
const itIsOver = (accountId: string): void => sql(`UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute' WHERE "Id" = '${uuid(accountId)}';`);

test('the first page says what it is, and a shared link has a title, a text and a picture', async ({ page, request }) => {
  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Know which customer needs you today');
  await expect(page.getByRole('button', { name: 'Look around' })).toBeInViewport();
  await expect(main(page).getByRole('link', { name: 'Create an account' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Sign in' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'See the code on GitHub' })).toHaveAttribute('href', GITHUB);
  await expect(page.getByText('Created by Luis Bragagnolo, Software Engineer & Cloud Architect')).toBeVisible();
  await expect(page.getByRole('note', { name: 'About this demo' })).toContainText('Demo. Don\'t enter real customers. Everything is deleted after 7 days at most.');
  await expect.poll(() => main(page).getByRole('img').evaluate((i: HTMLImageElement) => i.naturalWidth)).toBeGreaterThan(700);
  await expect(page).toHaveTitle(/customer manager/);

  // Without any script, as the preview of a link sees it.
  const sent = await request.get('/');
  const html = await sent.text();
  const tag = (name: string): string => new RegExp(`(?:name|property)="${name}" content="([^"]*)"`).exec(html)?.[1] ?? '';
  expect(tag('og:title')).toContain('customer manager');
  expect(tag('og:description').length).toBeGreaterThan(40);
  expect(tag('og:image')).toMatch(new RegExp(`^${process.env['BD_E2E_ORIGIN']}/`));
  const picture = await (await request.get(tag('og:image'))).body();
  expect([picture.toString('latin1', 1, 4), picture.readUInt32BE(16), picture.readUInt32BE(20)]).toEqual(['PNG', 1200, 627]);
  expect(sent.headers()['x-robots-tag']).toBeUndefined();
  expect((await request.get('/sign-in')).headers()['x-robots-tag']).toContain('noindex');
  // The words of the browser and those of the server are about the same numbers.
  await page.getByRole('note', { name: 'About this demo' }).getByRole('link').click();
  await expect(page.getByRole('heading', { name: 'About this demo' })).toBeVisible();
  await expect(main(page)).toContainText('ends after 24 hours');
  await page.getByRole('link', { name: 'Back' }).click();
  await expect(page.getByRole('button', { name: 'Look around' })).toBeVisible();
});

test('the invented towns have a distance, so "Nearest first" can be tried; there is no mail to check', async ({ page }) => {
  await lookAround(page);
  await page.goto('/companies');
  await page.getByRole('combobox', { name: 'Order' }).selectOption('Nearest first');
  const rows = page.getByRole('list', { name: 'Companies' }).getByRole('listitem');
  await expect(rows.first()).toContainText('in the same area');
  const miles = async (): Promise<number[]> => (await rows.allInnerTexts()).map((t) => (t.includes('in the same area') ? 0 : Number(/about ([\d,]+) mile/.exec(t)?.[1] ?? NaN)));
  const all = await miles();
  expect(all.length).toBeGreaterThan(20);
  expect(all).toEqual([...all].sort((a, b) => a - b));
  expect(new Set(all).size).toBe(4); // four towns
  for (const url of ['/', '/activity', '/settings']) {
    await page.goto(url);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await page.waitForLoadState('networkidle');
    await expect(page.getByRole('button', { name: 'Check mail' })).toHaveCount(0);
  }
});

test('look around: one press, and the three things to try', async ({ page }) => {
  const visitor = await lookAround(page);
  const line = page.getByRole('note', { name: 'About this demo' });
  const day = new Date(visitor.demo.endsUtc).toLocaleDateString('en-US', { month: 'long', day: 'numeric', timeZone: 'Asia/Tokyo' });
  await expect(line).toContainText(`Everything is deleted on ${day}.`);
  await expect(page.getByRole('dialog')).toHaveCount(0); // no introduction in the way

  const guide = card(page, 'Three things to try');
  await guide.getByRole('link', { name: 'See who needs you today' }).click();
  const first = card(page, 'Do this first');
  await expect(first.getByRole('heading', { name: 'Do this first' })).toBeInViewport();
  await expect(first).toContainText('Moonrise Bakery');
  await expect(first.getByRole('button', { name: /^Reply/ })).toBeVisible();
  await expect(main(page)).toContainText('Harbor Street Cafe');

  await guide.getByRole('link', { name: 'Write what happened' }).click();
  await page.getByRole('dialog').getByRole('button', { name: /^Ida from Harbor Street Cafe/ }).click();
  await expect(page.getByRole('dialog')).toContainText('Prepared example');
  await page.getByRole('button', { name: 'Looks right' }).click();
  await expect(page.getByText(/^Saved to/)).toBeVisible();

  await page.goto('/');
  await guide.getByRole('link', { name: 'See what the team did' }).click();
  await expect(page.getByRole('heading', { name: 'Team', level: 1 })).toBeVisible();
  await expect(main(page)).toContainText('Ana');
  await expect(main(page)).toContainText('Ben');

  await page.goto('/');
  await guide.getByRole('button', { name: 'Close' }).click();
  await expect(guide).toHaveCount(0);
  await page.reload();
  await expect(card(page, 'Do this first')).toBeVisible();
  await expect(guide).toHaveCount(0);

  // Without a password there is no way back, so it asks.
  await openMenu(page);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Leave' }).click();
  await expect(page.getByRole('button', { name: 'Look around' })).toBeVisible();
});

test('"No reply needed" takes the first one off Today, and Undo brings it back', async ({ page }) => {
  await lookAround(page);
  await page.goto('/');
  const first = card(page, 'Do this first');
  await expect(first).toContainText('Moonrise Bakery');
  await first.getByRole('button', { name: 'No reply needed: Moonrise Bakery' }).click();
  await expect(first).not.toContainText('Moonrise Bakery');
  await page.locator('bd-toasts').getByRole('button', { name: 'Undo' }).click();
  await expect(first).toContainText('Moonrise Bakery');
  await expect(first).toContainText('replied');
});

test('own words open the normal form, and every example can be saved', async ({ page }) => {
  await lookAround(page);
  const box = page.getByRole('textbox', { name: 'What happened?' });
  await box.fill('Talked to Leo about the weather');
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByRole('dialog')).toContainText('In this demo the AI knows only its examples.');
  await expect(page.getByRole('dialog').getByText('Talked to Leo about the weather').or(page.getByRole('dialog').getByRole('textbox').first())).toBeVisible();
  for (const start of [/^Talked to Odette/, /^Ida from/, /^Met Tessa/]) {
    await page.goto('/');
    await main(page).getByRole('button', { name: start }).click();
    await page.getByRole('button', { name: 'Looks right' }).click();
    await expect(page.getByText(/^Saved to/)).toBeVisible();
  }
});

test('Ana called them yesterday, so it asks first', async ({ page }) => {
  await lookAround(page);
  await openCompany(page, 'Paper Fox Books');
  await main(page).getByRole('button', { name: 'Write message' }).click();
  const question = page.getByRole('dialog');
  await expect(question).toContainText(/Ana( Torres)? called Leo.* yesterday/);
  await expect(question).toContainText('Contact them anyway?');
  await question.getByRole('button', { name: 'Contact them anyway' }).click();
  await expect(page.getByLabel('Template')).toBeVisible();
});

test('email is only pretend, drafts are prepared, and nobody can type a mailbox password', async ({ page }) => {
  await lookAround(page);
  await writeTo(page, 'Blue Heron Yoga');
  const window = page.getByRole('dialog', { name: 'Write message' });
  await expect(window).toContainText('Demo: nothing is really sent.');
  await expect(window.getByRole('button', { name: 'Open in my email app' })).toHaveCount(0);
  await window.getByRole('button', { name: 'Draft with AI' }).click();
  await expect(window).toContainText('Here is a prepared example.');
  const noticed = window.getByLabel(/^What did you notice/);
  if (await noticed.isVisible()) await noticed.fill('The studio has a new door.');
  await window.getByRole('button', { name: 'Send', exact: true }).click();
  await expect(page.getByText('Demo: nothing was sent. Your message to Tessa Bloom is saved as if it was.')).toBeVisible();
  await main(page).getByRole('button', { name: 'Show message' }).first().click();
  await expect(main(page).getByText('Demo: nothing was sent.')).toBeVisible();

  await page.goto('/settings');
  await expect(card(page, 'Email')).toContainText('Demo: email is only pretend.');
  await expect(card(page, 'Email').getByRole('textbox')).toHaveCount(0);
  await expect(card(page, 'AI')).toContainText('the AI is a prepared example');
  await expect(card(page, 'AI').getByLabel('Use AI')).toHaveCount(0);
  await expect(page.locator('input[type=password]')).toHaveCount(0); // neither a mailbox, nor a password they don't have
});

test('an account with sample data, a teammate, and the end for both', async ({ page, guest, watch, browser }) => {
  const other = async (): Promise<Page> => (await browser.newContext({ ignoreHTTPSErrors: true, baseURL: process.env['BD_E2E_ORIGIN'] })).newPage();
  test.setTimeout(60_000);
  const email = newEmail();
  await page.goto('/register');
  await expect(main(page)).toContainText("Use a password you don't use anywhere else.");
  await expect(main(page)).toContainText('No email is sent, and your address is not checked.');
  const visitor = await register(page, email, 'With sample data');
  expect((Date.parse(visitor.demo.endsUtc) - Date.now()) / 86_400_000).toBeCloseTo(7, 1);
  await expect(card(page, 'Three things to try')).toBeVisible();

  await page.goto('/team');
  await page.getByRole('button', { name: 'Invite somebody' }).click();
  await page.getByRole('dialog').getByLabel(/^Their email/).fill(newEmail());
  await page.getByRole('dialog').getByRole('button', { name: 'Make the link' }).click();
  await expect(page.getByRole('dialog').getByRole('link', { name: 'Open in my email app' })).toHaveCount(0);
  const address = await page.getByRole('dialog').getByLabel('Link', { exact: true }).inputValue();
  await page.getByRole('dialog').getByRole('button', { name: 'I have it' }).click();
  await guest.goto(address);
  await guest.getByLabel('Your name').fill('Kim');
  await guest.getByRole('textbox', { name: 'Password' }).fill(DEMO_PASSWORD);
  await guest.getByRole('button', { name: 'Join', exact: true }).click();
  await expect(guest.getByRole('heading', { name: /^Good /, level: 1 })).toBeVisible();
  await guest.goto('/companies?q=Moonrise');
  await expect(row(guest, 'Moonrise Bakery')).toBeVisible();

  // They can leave and come back.
  await openMenu(page);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await page.getByRole('link', { name: 'Sign in' }).click();
  const signIn = async (): Promise<void> => {
    await page.getByLabel('Email').fill(email);
    await page.getByRole('textbox', { name: 'Password' }).fill(DEMO_PASSWORD);
    await page.getByRole('button', { name: 'Sign in' }).click();
  };
  await signIn();
  await expect(card(page, 'Do this first')).toBeVisible();

  watch.expect(401, /\/api\/v1\//);
  itIsOver(visitor.accountId);
  // Somebody else starts a demo, and that deletes it. So here it is gone, not only over.
  await lookAround(await other());
  await expect(() => sql(`DO $$ BEGIN IF EXISTS (SELECT 1 FROM "Accounts" WHERE "Id" = '${uuid(visitor.accountId)}') THEN RAISE 'still there'; END IF; END $$;`)).toPass({ timeout: 15_000 });
  for (const p of [page, guest]) {
    await p.goto('/companies');
    await expect(p.getByRole('heading', { name: 'This demo is over' })).toBeVisible();
    await expect(p.getByRole('link', { name: 'See the code on GitHub' })).toHaveAttribute('href', GITHUB);
  }
  // Also for somebody who comes back by the door.
  await page.goto('/sign-in');
  await signIn();
  await expect(page.getByRole('heading', { name: 'This demo is over' })).toBeVisible();
  await page.getByRole('button', { name: 'Look around' }).click();
  await expect(card(page, 'Do this first')).toBeVisible();
});

test('an empty account starts like the first day in a real business', async ({ page }) => {
  await register(page, newEmail(), 'Empty');
  const skip = page.getByRole('dialog').getByRole('button', { name: 'Skip' });
  await skip.click();
  await expect(card(page, 'Getting started')).toBeVisible();
  await page.goto('/companies');
  await expect(main(page).getByRole('link', { name: 'Moonrise Bakery' })).toHaveCount(0);
  await expect(main(page).getByRole('button', { name: 'New company' }).first()).toBeVisible();
});

test('somebody who only looks around is told when it is over, in the middle of their work and later', async ({ page, watch }) => {
  const visitor = await lookAround(page);
  watch.expect(401, /\/api\/v1\//);
  itIsOver(visitor.accountId);
  await page.locator('nav a', { hasText: 'Companies' }).click();
  await expect(page.getByRole('heading', { name: 'This demo is over' })).toBeVisible();

  // Gone, not only over: the next day the account is no longer there at all.
  await page.getByRole('button', { name: 'Look around' }).click();
  await expect(card(page, 'Do this first')).toBeVisible();
  await page.context().clearCookies();
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'This demo is over' })).toBeVisible();
  await page.goto('/');
  await expect(page.getByRole('button', { name: 'Look around' })).toBeVisible();
});

test('two visitors at the same time have nothing in common', async ({ page, guest, watch }) => {
  watch.expect(404, /\/api\/v1\/companies\//);
  const [one, two] = await Promise.all([lookAround(page), lookAround(guest)]);
  expect(one.accountId).not.toBe(two.accountId);
  await page.goto('/companies');
  await page.getByRole('button', { name: 'New company' }).first().click();
  await page.getByRole('dialog').getByLabel(/^Company name/).fill('Only Mine Tailoring');
  await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
  await page.goto('/companies?q=Only%20Mine');
  await expect(row(page, 'Only Mine Tailoring')).toBeVisible();
  const { pathname } = new URL((await row(page, 'Only Mine Tailoring').getByRole('link', { name: 'Only Mine Tailoring', exact: true }).evaluate((a: HTMLAnchorElement) => a.href)));
  await guest.goto('/companies?q=Only%20Mine');
  await expect(main(guest).getByText('No companies match')).toBeVisible();
  const asked = guest.waitForResponse((r) => r.url().endsWith(`/api/v1${pathname}`));
  await guest.goto(pathname).catch(() => undefined);
  expect((await asked).status()).toBe(404);
});

test.describe('installed', () => {
  test.use({ serviceWorkers: 'allow' });
  test('the installed app opens the demo, also after a reload', async ({ page }) => {
    await page.goto('/');
    await page.evaluate(() => navigator.serviceWorker.ready);
    await page.reload();
    await expect.poll(() => page.evaluate(() => !!navigator.serviceWorker.controller)).toBe(true);
    await expect(page.getByRole('button', { name: 'Look around' })).toBeVisible();
    await lookAround(page);
    await page.reload();
    await expect(card(page, 'Do this first')).toBeVisible();
  });
});

/** The line takes its own room: nothing is under it, and it is there however far one scrolls. */
const nothingIsCovered = async (page: Page): Promise<void> => {
  for (const width of [320, 390, 1280]) {
    await page.setViewportSize({ width, height: 700 });
    for (const y of [0, 100_000]) {
      await page.evaluate((to) => scrollTo(0, to), y);
      const wrong = await page.evaluate(() => {
        const line = document.querySelector('bd-demo-line')!.getBoundingClientRect();
        const fixed = [...document.querySelectorAll('body *')].filter((e) => /fixed|sticky/.test(getComputedStyle(e).position) && !e.closest('bd-demo-line') && e.checkVisibility());
        const under = fixed.filter((e) => e.getBoundingClientRect().bottom > 0 && e.getBoundingClientRect().top < line.bottom - 1 && !e.matches('.skip'));
        return [...(line.top === 0 && line.height > 20 ? [] : [`the line is at ${line.top}, ${line.height} high`]), ...under.map((e) => `${e.tagName} is under it`)];
      });
      expect(wrong, `${page.url()} at ${width}, ${y ? 'end' : 'top'}`).toEqual([]);
    }
  }
};

test('the line of the demo never covers anything @desktop', async ({ page }) => {
  for (const url of ['/', '/register', '/about-demo', '/demo-over']) {
    await page.goto(url);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await nothingIsCovered(page);
  }
  await lookAround(page);
  for (const url of ['/', '/companies', '/deals', '/settings']) {
    await page.goto(url);
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await page.waitForLoadState('networkidle');
    await nothingIsCovered(page);
  }
});

test('axe, contrast, touch targets and labels of the pages outside', async ({ page, watch }) => {
  watch.expect(409, /look-around/);
  test.setTimeout(120_000);
  await checkAll(page, OUTSIDE);
});

for (const part of [0, 1, 2]) test(`axe, contrast, touch targets and labels of the sample business, part ${part + 1} of 3`, async ({ page }) => {
  test.setTimeout(120_000);
  await lookAround(page);
  await checkAll(page, INSIDE.filter((_, i) => i % 3 === part));
});

test('no sideways scrolling at 320, 390, 900 and 1280 px @desktop', async ({ page, watch }) => {
  watch.expect(409, /look-around/);
  test.setTimeout(120_000);
  await noSideways(page, OUTSIDE);
  await page.setViewportSize({ width: 1280, height: 800 });
  await lookAround(page);
  await noSideways(page, INSIDE);
});
