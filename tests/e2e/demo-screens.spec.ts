import { Page } from '@playwright/test';
import { INSIDE, OUTSIDE, lookAround } from './demo';
import { test } from './fixtures';
import { Screen, show } from './screens';

// Pictures to look at: tools/e2e.ps1 -Demo -Screenshots
const hour = new Date().getUTCHours();
// Where it is ten in the morning now, so the pictures always show an ordinary working day.
const ahead = ((10 - hour + 12 + 24) % 24) - 12;
test.use({ timezoneId: `Etc/GMT${ahead > 0 ? '-' : '+'}${Math.abs(ahead)}` });

for (const theme of ['light', 'dark']) {
  const take = async (page: Page, list: Screen[], device: string): Promise<void> => {
    for (const screen of list) {
      await show(page, screen);
      await page.waitForLoadState('networkidle');
      const inDialog = await page.locator('dialog[open]').count();
      await page.screenshot({ path: `screenshots/demo-${device}-${theme}/${screen.name}.png`, fullPage: !inDialog, animations: 'disabled' });
      if (['today', 'first-page'].includes(screen.name)) await page.screenshot({ path: `screenshots/demo-${device}-${theme}/${screen.name}-seen.png`, animations: 'disabled' });
    }
  };

  test(`the demo, ${theme}`, async ({ page, watch }, info) => {
    watch.expect(409, /look-around/);
    test.setTimeout(150_000);
    await page.addInitScript((t) => localStorage.setItem('bd-theme', t), theme);
    await take(page, OUTSIDE, info.project.name);
    await lookAround(page);
    await take(page, INSIDE, info.project.name);
  });
}
