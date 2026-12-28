import { defineConfig, devices } from '@playwright/test';

// Always through tools/e2e.ps1 (or `npm run smoke`, the same thing), which makes the throwaway database and starts both servers.
if (!/^bd_test_[0-9a-f]{32}$/.test(process.env['BD_E2E_DATABASE'] ?? '')) {
  throw new Error('Run the end-to-end tests with tools/e2e.ps1. They refuse any database that is not a throwaway bd_test_ one.');
}

const pictures = /screens\.spec\.ts/;
/** Makes the pictures of the introduction and the README, nothing else. */
const forHelp = /pictures\.spec\.ts/;
/** The published folder, as on a server (tools/e2e.ps1 -Published). */
const published = /published\.spec\.ts/;
const onlyPublished = !!process.env['BD_E2E_SITE'];

export default defineConfig({
  testDir: '.',
  outputDir: './test-results',
  fullyParallel: true,
  workers: onlyPublished ? 1 : Number(process.env['BD_E2E_WORKERS']) || 8,
  forbidOnly: true,
  timeout: 30_000,
  expect: { timeout: 7_000 },
  reporter: [['./summary.ts'], ['html', { outputFolder: './report', open: 'never' }]],
  testMatch: onlyPublished ? published : process.env['BD_E2E_PICTURES'] ? forHelp : /\.spec\.ts$/,
  testIgnore: onlyPublished || process.env['BD_E2E_PICTURES'] ? [] : process.env['BD_E2E_SCREENSHOTS'] ? [forHelp, published] : [pictures, forHelp, published],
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
  ],
});
