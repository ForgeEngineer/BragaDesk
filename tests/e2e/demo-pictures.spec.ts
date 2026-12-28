import { Page } from '@playwright/test';
import { lookAround } from './demo';
import { card, expect, test } from './fixtures';

// The pictures of the first page and of a shared link: tools/e2e.ps1 -Demo -Pictures. Everything in them is invented.
const PLACE = '../../src/BragaDesk.PWA/public/demo';
// Where it is ten in the morning now, so the page says "Good morning".
const ahead = ((10 - new Date().getUTCHours() + 36) % 24) - 12;
const timezoneId = `Etc/GMT${ahead > 0 ? '-' : '+'}${Math.abs(ahead)}`;

const ready = async (page: Page): Promise<void> => {
  await page.evaluate(() => document.fonts.ready);
  await page.waitForLoadState('networkidle');
};

/** Without what is only about the demo: the picture shows the app. */
const onlyTheApp = async (page: Page): Promise<void> => {
  await page.addStyleTag({ content: 'bd-demo-line, bd-demo-guide, .write, bd-toasts { display: none !important }' });
  await page.evaluate(() => document.documentElement.style.setProperty('--demo-line', '0px'));
};

test('pictures of the demo @desktop', async ({ browser, watch }) => {
  test.setTimeout(120_000);
  watch.expect(404, /\/demo\//); // the pictures that this makes
  const open = async (width: number, height: number, scale: number): Promise<Page> => {
    const context = await browser.newContext({ ignoreHTTPSErrors: true, serviceWorkers: 'block', baseURL: process.env['BD_E2E_ORIGIN'], timezoneId, viewport: { width, height }, deviceScaleFactor: scale, colorScheme: 'light' });
    return context.newPage();
  };
  for (const [name, width, height, scale] of [['today', 1280, 800, 1.25], ['today-phone', 390, 520, 2]] as const) {
    const page = await open(width, height, scale);
    await lookAround(page);
    await expect(card(page, 'Do this first')).toBeVisible();
    await onlyTheApp(page);
    await ready(page);
    for (const look of ['light', 'dark']) {
      await page.evaluate((t) => (document.documentElement.dataset['theme'] = t), look);
      await page.screenshot({ path: `${PLACE}/${name}-${look}.png`, animations: 'disabled' });
    }
    await page.context().close();
  }

  // For a shared link: few words, large, so it can be read when it is as small as a stamp.
  const page = await open(1200, 627, 1);
  await lookAround(page);
  await expect(card(page, 'Do this first')).toBeVisible();
  await ready(page);
  await page.evaluate(() => {
    document.documentElement.dataset['theme'] = 'light';
    const [root, style] = [document.createElement('div'), document.createElement('style')];
    style.textContent = `
      body { background: var(--bg); } bd-demo-line, app-root > *:not(.share) { display: none !important; }
      .share { position: fixed; inset: 0; display: grid; grid-template-columns: 540px 1fr; align-items: center; gap: 44px; padding: 0 0 0 64px; background: var(--bg); overflow: hidden; }
      .share .brand { display: flex; align-items: center; gap: 16px; font-size: 34px; font-weight: 700; } .share h1 { margin: 30px 0 22px; font-size: 62px; line-height: 1.08; } .share .say { font-size: 28px; line-height: 1.35; color: var(--muted); }
      .share .list { display: grid; gap: 22px; margin-right: 44px; }
      .share .item { padding: 26px 30px; border: 1px solid var(--border); border-radius: 22px; background: var(--card); box-shadow: var(--shadow); font-size: 25px; line-height: 1.35; }
      .share .item.top { border: 4px solid var(--urgent); } .share .item .kind { color: var(--urgent); font-size: 22px; font-weight: 700; } .share .item strong { display: block; font-size: 32px; }`;
    root.className = 'share';
    const names = [...document.querySelectorAll('bd-today-item')].slice(0, 3).map((i) => [i.querySelector('.name a')!.textContent!.trim(), i.querySelector('.why')!.textContent!.trim()]);
    root.innerHTML = `<div><p class="brand"><img src="icons/icon.svg" alt="" width="60" height="60"> BragaDesk</p><h1>Know which customer needs you today</h1><p class="say">A simple customer manager for small businesses</p></div><div class="list"></div>`;
    for (const [i, [name, why]] of names.entries()) {
      const item = document.createElement('div');
      item.className = i ? 'item' : 'item top';
      if (!i) item.append(Object.assign(document.createElement('span'), { className: 'kind', textContent: 'Do this first' }));
      item.append(Object.assign(document.createElement('strong'), { textContent: name }), Object.assign(document.createElement('span'), { textContent: why }));
      root.querySelector('.list')!.append(item);
    }
    document.head.append(style);
    document.querySelector('app-root')!.append(root);
  });
  await ready(page);
  await page.screenshot({ path: `${PLACE}/share.png`, animations: 'disabled' });
});
