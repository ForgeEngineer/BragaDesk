// Draws the PNG icons from public/icons/icon.svg. Run by hand when the icon changes: node scripts/make-icons.mjs
import { chromium } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const dir = new URL('../public/icons/', import.meta.url);
const svg = readFileSync(new URL('icon.svg', dir), 'utf8');
const browser = await chromium.launch();
for (const [file, size, art] of [
  ['icon-192.png', 192, svg],
  ['icon-512.png', 512, svg],
  // Maskable: no rounded corners of its own, and the mark well inside the safe circle.
  ['icon-maskable-512.png', 512, svg.replace(' rx="15"', '').replace('viewBox="0 0 64 64"', 'viewBox="-6 -6 76 76" style="background:#0E6B5F"')],
]) {
  const page = await browser.newPage({ viewport: { width: size, height: size } });
  await page.setContent(`<style>*{margin:0}svg{display:block;width:${size}px;height:${size}px}</style>${art}`);
  await page.screenshot({ path: fileURLToPath(new URL(file, dir)), omitBackground: true });
}
await browser.close();
