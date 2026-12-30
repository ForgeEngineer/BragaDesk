import { defineConfig, devices } from '@playwright/test';

// Always through tools/e2e.ps1 (or `npm run smoke`, the same thing), which makes the throwaway database and starts both servers.
if (!/^bd_test_[0-9a-f]{32}$/.test(process.env['BD_E2E_DATABASE'] ?? '')) {
  throw new Error('Run the end-to-end tests with tools/e2e.ps1. They refuse any database that is not a throwaway bd_test_ one.');
}

const pictures = /screens\.spec\.ts/;
/** Makes the pictures of the introduction and the README, nothing else. */
const forHelp = /(?<!demo-)pictures\.spec\.ts/;
/** The published folder, as on a server (tools/e2e.ps1 -Published). */
const published = /published\.spec\.ts/;
/** The public demo, on the published folder too (tools/e2e.ps1 -Demo). */
const demo = /demo\.spec\.ts/;
const demoLast = /demo-full\.spec\.ts/;
const demoShots = /demo-screens\.spec\.ts/;
const demoPictures = /demo-pictures\.spec\.ts/;
const allDemo = [demo, demoLast, demoShots, demoPictures];
const isDemo = !!process.env['BD_E2E_DEMO'];
const onlyPublished = !!process.env['BD_E2E_SITE'] && !isDemo;
const [shots, pics] = [!!process.env['BD_E2E_SCREENSHOTS'], !!process.env['BD_E2E_PICTURES']];
const ofDemo = pics ? [demoPictures] : shots ? [demo, demoShots] : [demo];

export default defineConfig({
  testDir: '.',
  outputDir: './test-results',
  fullyParallel: true,
  workers: onlyPublished ? 1 : Number(process.env['BD_E2E_WORKERS']) || (isDemo ? 4 : 8),
  forbidOnly: true,
  timeout: 30_000,
  expect: { timeout: 7_000 },
  reporter: [['./summary.ts'], ['html', { outputFolder: './report', open: 'never' }]],
  testMatch: isDemo ? ofDemo : onlyPublished ? published : process.env['BD_E2E_PICTURES'] ? forHelp : /\.spec\.ts$/,
  testIgnore: isDemo ? [] : onlyPublished || process.env['BD_E2E_PICTURES'] ? [] : process.env['BD_E2E_SCREENSHOTS'] ? [forHelp, published, ...allDemo] : [pictures, forHelp, published, ...allDemo],
  use: {
    baseURL: process.env['BD_E2E_ORIGIN'],
    ignoreHTTPSErrors: true,
    locale: 'en-US',
    // Not the account's zone, on purpose: "today" must come from the account (America/New_York).
    timezoneId: 'Asia/Tokyo',
    // Requests must be visible to the tests; offline.spec.ts turns the service worker on again.
    serviceWorkers: 'block',
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'desktop', use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 800 } } },
    { name: 'phone', grepInvert: /@desktop/, use: { ...devices['Pixel 7'], viewport: { width: 390, height: 844 } } },
    // Fills the demo completely, so nobody else may still be busy in it.
    ...(isDemo && !pics ? [{ name: 'full', testMatch: demoLast, dependencies: ['desktop', 'phone'], use: { ...devices['Desktop Chrome'], viewport: { width: 1280, height: 800 } } }] : []),
  ],
});
