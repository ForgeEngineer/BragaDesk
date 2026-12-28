import AxeBuilder from '@axe-core/playwright';
import { Page } from '@playwright/test';
import { expect } from './fixtures';
import { Screen, show } from './screens';

// What every screen is checked for, in every look. Used by themes.spec.ts and demo.spec.ts.

/** Runs in the page: every visible text whose contrast is under 4.5:1, every control under 44px, and sideways scrolling. */
export function inspect(): string[] {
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
export async function checkAll(page: Page, list: Screen[], part?: { index: number; of: number }): Promise<void> {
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

/** At every width from the smallest phone to a desktop. */
export const noSideways = async (page: Page, list: Screen[]): Promise<void> => {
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
