import AxeBuilder from '@axe-core/playwright';
import { Page } from '@playwright/test';
import { card, expect, test } from './fixtures';
import {
  AI_FAILS, ASKS_FIRST, NOT_VALID, NO_COMPANY, SIGNED_OUT, Screen, UPDATING, emailScreens, fill, helpScreens, importScreens, linkScreens, memberScreens, quietScreens, replyScreens, screens, show, teamScreens,
} from './screens';

/** Runs in the page: every visible text whose contrast is under 4.5:1, every control under 44px, and sideways scrolling. */
function inspect(): string[] {
  const problems: string[] = [];
  const canvas = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!;
  const rgba = (color: string): number[] => {
    canvas.clearRect(0, 0, 1, 1);
    canvas.fillStyle = color;
    canvas.fillRect(0, 0, 1, 1);
    const [r, g, b, a] = canvas.getImageData(0, 0, 1, 1).data;
    return [r, g, b, a / 255];
  };
  const over = (top: number[], under: number[]): number[] => [0, 1, 2].map((i) => top[i] * top[3] + under[i] * (1 - top[3])).concat(1);
  const light = (c: number[]): number => {
    const [r, g, b] = c.map((v) => ((v /= 255) <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const ratio = (a: number[], b: number[]): number => {
    const [x, y] = [light(a), light(b)].sort((m, n) => n - m);
    return (x + 0.05) / (y + 0.05);
  };
  const background = (element: Element | null): number[] => {
    const layers: number[][] = [];
    for (let e = element; e; e = e.parentElement) {
      const c = rgba(getComputedStyle(e).backgroundColor);
      if (c[3] > 0) layers.push(c);
      if (c[3] === 1) break;
    }
    return layers.reduceRight((under, top) => over(top, under), [255, 255, 255, 1]);
  };
  const visible = (e: Element): boolean => e.checkVisibility({ opacityProperty: true, visibilityProperty: true }) && e.getBoundingClientRect().width > 1;
  const dialog = [...document.querySelectorAll('dialog[open]')].at(-1);
  const inScope = (e: Element): boolean => !dialog || dialog.contains(e);
  const say = (e: Element): string => `<${e.tagName.toLowerCase()}> "${(e.getAttribute('aria-label') ?? e.textContent ?? '').trim().slice(0, 40)}"`;

  const check = (e: Element, color: string, what: string): void => {
    const under = background(e);
    const r = ratio(over(rgba(color), under), under);
    if (r < 4.5) problems.push(`contrast ${r.toFixed(2)} ${what} ${say(e)}`);
  };
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walker.nextNode()) {
    const parent = walker.currentNode.parentElement!;
    if (walker.currentNode.textContent!.trim() && !/^(SCRIPT|STYLE|NOSCRIPT|OPTION)$/.test(parent.tagName) && visible(parent) && inScope(parent)) {
      check(parent, getComputedStyle(parent).color, 'text');
    }
  }
  for (const e of document.querySelectorAll<HTMLInputElement>('input, textarea, select')) {
    if (!visible(e) || !inScope(e) || /^(checkbox|radio)$/.test(e.type)) continue;
    check(e, getComputedStyle(e).color, 'field');
    if (e.placeholder) check(e, getComputedStyle(e, '::placeholder').color, 'placeholder');
  }

  for (const e of document.querySelectorAll('button, select, textarea, input, nav a, a.bd-btn, summary, .name > a, .link, .who, .links a, .with a, .title > a, a.title, a.name, dd a')) {
    if (!visible(e) || !inScope(e)) continue;
    const box = (/^(checkbox|radio)$/.test((e as HTMLInputElement).type) ? e.closest('label')! : e).getBoundingClientRect();
    if (box.height < 43.5 || box.width < 43.5) problems.push(`touch target ${Math.round(box.width)}x${Math.round(box.height)} ${say(e)}`);
  }

  const width = document.documentElement.clientWidth;
  if (document.documentElement.scrollWidth > width) {
    const wide = [...document.querySelectorAll('body *')].filter((e) => visible(e) && e.getBoundingClientRect().right > width + 1).slice(0, 3);
    problems.push(`scrolls sideways: ${document.documentElement.scrollWidth} > ${width}; ${wide.map(say).join(', ')}`);
  }
  for (const e of document.querySelectorAll('bd-menu .list')) {
    const box = e.getBoundingClientRect();
    if (box.left < 0 || box.right > width) problems.push(`menu off the screen: ${Math.round(box.left)} to ${Math.round(box.right)} of ${width}`);
  }
  if (dialog && dialog.scrollWidth > dialog.clientWidth) problems.push(`dialog scrolls sideways: ${dialog.scrollWidth} > ${dialog.clientWidth}`);
  return [...new Set(problems)];
}

/** The four themes, then high contrast over a light and the dark one (what it changes depends on nothing else). */
const LOOKS = [
  ...['light', 'dark', 'ocean', 'sunset'].map((theme) => ({ theme, contrast: '' })),
  ...['light', 'dark', 'ocean', 'sunset'].map((theme) => ({ theme, contrast: 'high' })),
];

const wear = (page: Page, look: (typeof LOOKS)[number]): Promise<void> =>
  page.evaluate(({ theme, contrast }) => {
    document.documentElement.dataset['theme'] = theme;
    if (contrast) document.documentElement.dataset['contrast'] = contrast;
    else delete document.documentElement.dataset['contrast'];
  }, look);

/** axe-core with the WCAG 2.1 A and AA rules. Only the colors differ between looks, so the rest runs once per screen. */
async function axe(page: Page, onlyColors: boolean): Promise<string[]> {
  const builder = new AxeBuilder({ page });
  const { violations } = await (onlyColors ? builder.withRules(['color-contrast']) : builder.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'best-practice'])).analyze();
  return violations.filter((v) => v.impact === 'serious' || v.impact === 'critical')
    .map((v) => `axe ${v.impact} ${v.id}: ${v.nodes.slice(0, 3).map((n) => `${n.target.join(' ')} ${n.any[0]?.message ?? ''}`).join(' | ')}`);
}

/** Structure that axe calls "moderate" or does not know, but this app promises. */
function structure(): string[] {
  const visible = [...document.querySelectorAll('h1')].filter((h) => h.checkVisibility());
  const fields = [...document.querySelectorAll<HTMLInputElement>('input, select, textarea')].filter((f) => f.checkVisibility() && !f.labels?.length && !f.getAttribute('aria-label'));
  // Every page and every window has its "?". The introduction and the help panel are help themselves.
  const front = [...document.querySelectorAll('dialog[open]')].at(-1);
  const helped = front ? !!front.closest('bd-introduction, bd-help-panel') || !!front.querySelector('bd-help-button') : visible.every((h) => !!h.closest('bd-title')?.querySelector('bd-help-button'));
  return [
    ...(helped ? [] : ['no "?" next to its title']),
    ...(visible.length === 1 ? [] : [`${visible.length} h1`]),
    ...fields.map((f) => `field without a label: ${f.name}`),
  ];
}

/** With `part`, only that part is checked. The ones before it are opened too, for lists where each adds to the one before. */
async function checkAll(page: Page, list: Screen[], part?: { index: number; of: number }): Promise<void> {
  const found: string[] = [];
  const size = part ? Math.ceil(list.length / part.of) : list.length;
  const from = (part?.index ?? 0) * size;
  for (const [i, screen] of list.slice(0, from + size).entries()) {
    await show(page, screen);
    if (i < from) continue;
    if (!screen.isBare) found.push(...(await page.evaluate(structure)).map((p) => `${screen.name}: ${p}`));
    for (const look of LOOKS) {
      await wear(page, look);
      const problems = [...(await page.evaluate(inspect)), ...(await axe(page, look !== LOOKS[0]))];
      found.push(...problems.map((p) => `${screen.name}, ${look.theme}${look.contrast && ' in high contrast'}: ${p}`));
    }
  }
  expect(found).toEqual([]);
}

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

const noSideways = async (page: Page, list: Screen[]): Promise<void> => {
  const found: string[] = [];
  for (const screen of list) {
    await page.setViewportSize({ width: 320, height: 700 });
    await show(page, screen);
    for (const width of [320, 390, 900, 1280]) {
      await page.setViewportSize({ width, height: 800 });
      await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));
      const problems = (await page.evaluate(inspect)).filter((p) => p.includes('sideways') || p.includes('off the screen'));
      found.push(...problems.map((p) => `${screen.name} at ${width}: ${p}`));
    }
  }
  expect(found).toEqual([]);
};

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
