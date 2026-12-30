import { Page } from '@playwright/test';
import { card, expect, test } from './fixtures';
import {
  AI_FAILS, ASKS_FIRST, NOT_VALID, NO_COMPANY, SIGNED_OUT, Screen, UPDATING, emailScreens, fill, helpScreens, importScreens, linkScreens, memberScreens, nearestScreens, noReplyScreens, quietScreens, replyScreens, screens, show, teamScreens,
} from './screens';
import { checkAll, inspect, noSideways } from './looks';

// In parts, so they run side by side.
const PARTS = 8;
for (let part = 0; part < PARTS; part++) {
  test(`axe, contrast, touch targets and labels of every screen in every look, part ${part + 1} of ${PARTS}`, async ({ page, account, watch }) => {
    watch.expect(503, AI_FAILS);
    test.setTimeout(120_000);
    await checkAll(page, screens(await fill(account)).filter((_, i) => i % PARTS === part));
  });
}

// Sets its own widths, so once is enough.
for (let part = 0; part < 3; part++) test(`no sideways scrolling at 320, 390, 900 and 1280 px, part ${part + 1} of 3 @desktop`, async ({ page, account, watch }) => {
  watch.expect(503, AI_FAILS);
  test.setTimeout(120_000);
  const list = screens(await fill(account)).filter((_, i) => i % 3 === part);
  const found: string[] = [];
  for (const screen of list) {
    await page.setViewportSize({ width: 320, height: 700 });
    await show(page, screen);
    for (const width of [320, 390, 900, 1280]) {
      await page.setViewportSize({ width, height: 800 });
      await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)))); // an open menu moves on resize
      const problems = (await page.evaluate(inspect)).filter((p) => p.includes('sideways') || p.includes('off the screen'));
      found.push(...problems.map((p) => `${screen.name} at ${width}: ${p}`));
    }
  }
  expect(found).toEqual([]);
});

// In order, because each adds to the one before; a later part adds the data without looking at the earlier ones.
for (const part of [0, 1, 2]) test(`axe, contrast, touch targets and labels of every screen of a team, part ${part + 1} of 3`, async ({ page, account, ana }) => {
  test.setTimeout(150_000);
  const list = teamScreens(account, ana.account);
  const size = Math.ceil(list.length / 3);
  for (const screen of list.slice(0, part * size)) await screen.before?.();
  await checkAll(page, list.slice(part * size, (part + 1) * size));
});

test('axe, contrast, touch targets and labels of joining with a link', async ({ guest, account, ana, watch }) => {
  watch.expect(404, NOT_VALID);
  test.setTimeout(120_000);
  await checkAll(guest, linkScreens(account, ana.account));
});

test('joining with a link: no sideways scrolling at 320, 390, 900 and 1280 px @desktop', async ({ guest, account, ana, watch }) => {
  watch.expect(404, NOT_VALID);
  test.setTimeout(90_000);
  await noSideways(guest, linkScreens(account, ana.account));
});

test.describe('a new member', () => {
  test.use({ newcomer: true });
  test('axe, contrast, touch targets and labels of what a member sees', async ({ account, ana }) => {
    test.setTimeout(150_000);
    await checkAll(ana.page, memberScreens(account, ana.account));
  });
  test('what a member sees: no sideways scrolling at 320, 390, 900 and 1280 px @desktop', async ({ account, ana }) => {
    test.setTimeout(90_000);
    await noSideways(ana.page, memberScreens(account, ana.account));
  });
});

test('a team: no sideways scrolling at 320, 390, 900 and 1280 px @desktop', async ({ page, account, ana }) => {
  test.setTimeout(150_000);
  await noSideways(page, teamScreens(account, ana.account));
});

test('axe, contrast and touch targets of a quiet Today and of the starter templates', async ({ page, account }) => {
  test.setTimeout(120_000);
  await checkAll(page, quietScreens(account));
});

// In parts, so they run side by side: as one test it needed up to 181 seconds.
for (const index of [0, 1, 2]) test(`axe, contrast, touch targets and labels of every state of sending an email, part ${index + 1} of 3`, async ({ page, account, watch }) => {
  watch.expect(409, ASKS_FIRST);
  test.setTimeout(150_000);
  await checkAll(page, emailScreens(account), { index, of: 3 });
});

for (const width of [320, 390, 1280]) test(`no sideways scrolling while sending an email at ${width} px @desktop`, async ({ page, account, watch }) => {
  watch.expect(409, ASKS_FIRST);
  test.setTimeout(90_000);
  await page.setViewportSize({ width, height: 800 });
  for (const screen of emailScreens(account)) {
    await show(page, screen);
    expect((await page.evaluate(inspect)).filter((p) => p.includes('sideways')), screen.name).toEqual([]);
  }
});

// In halves, so they run side by side; the first screen of all makes the contacts.
for (const half of [0, 1]) test(`axe, contrast, touch targets and labels of every state of reading replies, part ${half + 1} of 2`, async ({ page, account }) => {
  test.setTimeout(150_000);
  await checkAll(page, replyScreens(account).filter((s, i) => i === 0 || (i < 7) === (half === 0)));
});

for (const width of [320, 390, 1280]) test(`no sideways scrolling while reading replies at ${width} px @desktop`, async ({ page, account }) => {
  test.setTimeout(120_000);
  await page.setViewportSize({ width, height: 800 });
  for (const screen of replyScreens(account)) {
    await show(page, screen);
    expect((await page.evaluate(inspect)).filter((p) => p.includes('sideways')), screen.name).toEqual([]);
  }
});

test('axe, contrast, touch targets and labels of "No reply needed"', async ({ page, account }) => {
  test.setTimeout(90_000);
  await checkAll(page, noReplyScreens(account));
});

test('"No reply needed": no sideways scrolling at 320, 390, 900 and 1280 px @desktop', async ({ page, account }) => {
  await noSideways(page, noReplyScreens(account));
});

// The second half adds the data of the first without looking at it.
for (const part of [0, 1]) test(`axe, contrast, touch targets and labels of "Nearest first" and "Check mail", part ${part + 1} of 2`, async ({ page, account }) => {
  test.setTimeout(150_000);
  const list = nearestScreens(account);
  for (const screen of list.slice(0, part * 6)) await screen.before?.();
  await checkAll(page, part ? list.slice(6) : list.slice(0, 6));
});

test('"Nearest first" and "Check mail": no sideways scrolling at 320, 390, 900 and 1280 px @desktop', async ({ page, account }) => {
  test.setTimeout(120_000);
  await noSideways(page, nearestScreens(account));
});

test('axe, contrast, touch targets and labels of importing a list and of the About page', async ({ page, account, watch }) => {
  void account;
  watch.expect(422, NO_COMPANY);
  test.setTimeout(150_000);
  await checkAll(page, importScreens());
});

for (const width of [320, 390, 1280]) test(`no sideways scrolling while importing a list at ${width} px @desktop`, async ({ page, account, watch }) => {
  void account;
  watch.expect(422, NO_COMPANY);
  test.setTimeout(90_000);
  await page.setViewportSize({ width, height: 800 });
  for (const screen of importScreens()) {
    await show(page, screen);
    expect((await page.evaluate(inspect)).filter((p) => p.includes('sideways')), screen.name).toEqual([]);
  }
});

for (const width of [320, 390, 1280]) test(`no sideways scrolling on a quiet Today at ${width} px @desktop`, async ({ page, account }) => {
  await page.setViewportSize({ width, height: 800 });
  for (const screen of quietScreens(account)) {
    await show(page, screen);
    expect((await page.evaluate(inspect)).filter((p) => p.includes('sideways')), screen.name).toEqual([]);
  }
});

test.describe('new here', () => {
  test.use({ newcomer: true });
  // In parts, so they run side by side. A screen that is left to another part still adds its data.
  for (const part of [0, 1, 2]) test(`axe, contrast, touch targets and labels of the introduction, the help and empty pages, part ${part + 1} of 3`, async ({ page, account }) => {
    test.setTimeout(150_000);
    const list = helpScreens(account);
    const size = Math.ceil(list.length / 3);
    for (const screen of list.slice(0, part * size)) await screen.before?.();
    await checkAll(page, list.slice(part * size, (part + 1) * size));
  });

  for (const width of [320, 390, 1280]) test(`no sideways scrolling in the introduction and the help at ${width} px @desktop`, async ({ page, account }) => {
    test.setTimeout(120_000);
    await page.setViewportSize({ width, height: 800 });
    for (const screen of helpScreens(account)) {
      await show(page, screen);
      expect((await page.evaluate(inspect)).filter((p) => p.includes('sideways')), screen.name).toEqual([]);
    }
  });
});

test('contrast, touch targets and width of the signed-out screens', async ({ page, watch }) => {
  watch.expect(503, UPDATING);
  test.setTimeout(120_000);
  await checkAll(page, SIGNED_OUT);
});

const html = (page: Page) => page.locator('html');
const colors = (page: Page) => page.getByRole('button', { name: 'Colors and contrast' });

/** Notes the look at every paint from the very first one: a flash of another theme would be in the list. */
const recordPaints = (page: Page): Promise<unknown> =>
  page.addInitScript(() => {
    const seen = ((window as unknown as { looks: string[] }).looks = []) as string[];
    const note = (): void => {
      if (document.body) {
        const look = `${document.documentElement.dataset['theme']} ${document.documentElement.dataset['contrast'] ?? 'normal'}`;
        if (seen.at(-1) !== look) seen.push(look);
      }
      requestAnimationFrame(note);
    };
    requestAnimationFrame(note);
  });
const looks = (page: Page): Promise<string[]> => page.evaluate(() => (window as unknown as { looks: string[] }).looks);

test('the chosen theme and high contrast stay after a reload, with no flash', async ({ page, account }) => {
  void account;
  await recordPaints(page);
  await page.goto('/');
  await colors(page).click();
  for (const theme of ['Dark', 'Ocean', 'Sunset']) {
    await page.getByRole('button', { name: theme }).click();
    await expect(html(page)).toHaveAttribute('data-theme', theme.toLowerCase());
  }
  await page.getByLabel('High contrast').check();
  await expect(html(page)).toHaveAttribute('data-contrast', 'high');
  await expect(html(page)).toHaveCSS('--text', '#000000');
  await expect(html(page)).toHaveAttribute('data-theme', 'sunset'); // works over the theme, does not replace it

  await page.reload();
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();
  expect(await looks(page)).toEqual(['sunset high']);

  // The same choice, in Settings.
  await page.goto('/settings');
  const look = card(page, 'Appearance');
  await expect(look.getByRole('button', { name: 'Sunset' })).toHaveAttribute('aria-pressed', 'true');
  await look.getByLabel('High contrast').uncheck();
  await expect(html(page)).not.toHaveAttribute('data-contrast');
});

test('signed out: matches the device until something is chosen', async ({ page }) => {
  await page.emulateMedia({ colorScheme: 'dark' });
  await recordPaints(page);
  await page.goto('/sign-in');
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  expect(await looks(page)).toEqual(['dark normal']);
  await colors(page).click();
  await expect(page.getByRole('button', { name: 'Match my device' })).toHaveAttribute('aria-pressed', 'true');
  await page.emulateMedia({ colorScheme: 'light' });
  await expect(html(page)).toHaveAttribute('data-theme', 'light');
  await page.getByRole('button', { name: 'Ocean' }).click();
  await page.emulateMedia({ colorScheme: 'dark' });
  await expect(html(page)).toHaveAttribute('data-theme', 'ocean');
  await page.reload();
  await expect(html(page)).toHaveAttribute('data-theme', 'ocean');
});
