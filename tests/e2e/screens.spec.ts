import { test } from './fixtures';
import {
  AI_FAILS, ASKS_FIRST, NOT_VALID, NO_COMPANY, SIGNED_OUT, Screen, UPDATING, emailScreens, fill, helpScreens, importScreens, linkScreens, memberScreens, nearestScreens, noReplyScreens, quietScreens, replyScreens, screens, show, teamScreens,
} from './screens';

// Pictures to look at, not a comparison: tools/e2e.ps1 -Screenshots
const themes = ['light', 'dark'];

for (const theme of themes) {
  const take = async (page: import('@playwright/test').Page, list: Screen[], device: string): Promise<void> => {
    await page.addInitScript((t) => localStorage.setItem('bd-theme', t), theme);
    for (const screen of list) {
      await show(page, screen);
      const inDialog = await page.locator('dialog[open]').count();
      await page.screenshot({ path: `screenshots/${device}-${theme}/${screen.name}.png`, fullPage: !inDialog, animations: 'disabled' });
      if (['deals', 'company', 'sign-in'].includes(screen.name)) {
        await page.evaluate(() => (document.documentElement.dataset['contrast'] = 'high'));
        await page.screenshot({ path: `screenshots/${device}-${theme}/${screen.name}-high-contrast.png`, fullPage: true, animations: 'disabled' });
      }
    }
  };

  test(`pictures, ${theme}`, async ({ page, account, watch }, info) => {
    watch.expect(503, AI_FAILS);
    test.setTimeout(120_000);
    const list = screens(await fill(account));
    await take(page, list, info.project.name);
    if (info.project.name !== 'desktop') return;
    await page.setViewportSize({ width: 1920, height: 1000 });
    for (const screen of list.filter((s) => ['companies', 'deals'].includes(s.name))) {
      await show(page, screen);
      await page.screenshot({ path: `screenshots/desktop-${theme}/${screen.name}-1920.png`, animations: 'disabled' });
    }
  });

  test(`pictures, a quiet Today, ${theme}`, async ({ page, account }, info) => {
    await take(page, quietScreens(account), info.project.name);
  });

  test(`pictures, nearest first and check mail, ${theme}`, async ({ page, account }, info) => {
    test.setTimeout(90_000);
    await take(page, nearestScreens(account), info.project.name);
  });

  test(`pictures, sending an email, ${theme}`, async ({ page, account, watch }, info) => {
    watch.expect(409, ASKS_FIRST);
    test.setTimeout(90_000);
    await take(page, emailScreens(account), info.project.name);
  });

  test(`pictures, a team, ${theme}`, async ({ page, account, ana }, info) => {
    test.setTimeout(120_000);
    await take(page, teamScreens(account, ana.account), info.project.name);
  });

  test(`pictures, a team, joining with a link, ${theme}`, async ({ guest, account, ana, watch }, info) => {
    watch.expect(404, NOT_VALID);
    await take(guest, linkScreens(account, ana.account), info.project.name);
  });

  test(`pictures, importing a list, ${theme}`, async ({ page, account, watch }, info) => {
    void account;
    watch.expect(422, NO_COMPANY);
    test.setTimeout(90_000);
    await take(page, importScreens(), info.project.name);
  });

  test(`pictures, no reply needed, ${theme}`, async ({ page, account }, info) => {
    await take(page, noReplyScreens(account), info.project.name);
  });

  test(`pictures, reading replies, ${theme}`, async ({ page, account }, info) => {
    test.setTimeout(120_000);
    await take(page, replyScreens(account), info.project.name);
  });

  test.describe('new here', () => {
    test.use({ newcomer: true });
    test(`pictures, a team, what a member sees, ${theme}`, async ({ account, ana }, info) => {
      test.setTimeout(90_000);
      await take(ana.page, memberScreens(account, ana.account), info.project.name);
    });
    test(`pictures, introduction and help, ${theme}`, async ({ page, account }, info) => {
      test.setTimeout(120_000);
      await take(page, helpScreens(account), info.project.name);
    });
  });

  test(`pictures, signed out, ${theme}`, async ({ page, watch }, info) => {
    watch.expect(503, UPDATING);
    await take(page, SIGNED_OUT, info.project.name);
  });
}
