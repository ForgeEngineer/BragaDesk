import { Locator, Page, expect } from '@playwright/test';

import { Screen } from './screens';

// What the tests of the public demo share: tools/e2e.ps1 -Demo

export const main = (page: Page): Locator => page.getByRole('main');

export interface Visitor { accountId: string; userId: string; demo: { endsUtc: string } }

/** What the app learns about who is signed in, while `action` signs them in. */
const signedInBy = async (page: Page, action: () => Promise<unknown>): Promise<Visitor> => {
  const [answer] = await Promise.all([page.waitForResponse((r) => r.url().endsWith('/api/v1/auth/me') && r.ok(), { timeout: 20_000 }), action()]);
  const visitor = await answer.json();
  await expect(page.getByRole('heading', { name: /^Good /, level: 1 })).toBeVisible();
  return visitor;
};

/** One press on "Look around", as a visitor does it. */
export async function lookAround(page: Page): Promise<Visitor> {
  await page.goto('/');
  return signedInBy(page, () => page.getByRole('button', { name: 'Look around' }).click());
}

export const DEMO_PASSWORD = 'Only-For-The-Demo-1';

export async function register(page: Page, email: string, start: 'With sample data' | 'Empty'): Promise<Visitor> {
  await page.goto('/');
  await main(page).getByRole('link', { name: 'Create an account' }).click();
  await page.getByLabel('Your name').fill('Pat Moss');
  await page.getByLabel('Business name').fill('Moss Garden Care');
  await page.getByLabel('Email').fill(email);
  await page.getByRole('textbox', { name: 'Password' }).fill(DEMO_PASSWORD);
  await page.getByRole('radio', { name: start }).check();
  return signedInBy(page, () => page.getByRole('button', { name: 'Create account' }).click());
}

const FULL = { status: 409, contentType: 'application/problem+json', body: JSON.stringify({ code: 'demo_full', detail: 'The demo has as many visitors as it can hold right now. Places get free every hour, so please try again later.' }) };

export const OUTSIDE: Screen[] = [
  { name: 'first-page', url: '/', ready: 'Know which customer needs you today' },
  { name: 'first-page-full', url: '/', ready: 'Know which customer needs you today', open: async (p) => {
    await p.route('**/api/v1/demo/look-around', (route) => route.fulfill(FULL), { times: 1 });
    await p.getByRole('button', { name: 'Look around' }).click();
    await expect(p.getByRole('alert')).toContainText('as many visitors');
  } },
  { name: 'register', url: '/register', ready: 'This is a demo.' },
  { name: 'about-demo', url: '/about-demo', ready: 'What is saved' },
  { name: 'over', url: '/demo-over', ready: 'This demo is over' },
  { name: 'sign-in', url: '/sign-in', ready: "Can't sign in any more?" },
];

const example = async (p: Page): Promise<void> => {
  await p.getByRole('link', { name: 'Write what happened' }).click();
  await p.getByRole('dialog').getByRole('button', { name: /^Talked to Odette/ }).click();
  await expect(p.getByRole('button', { name: 'Looks right' })).toBeEnabled();
};

export const openCompany = async (p: Page, name: string): Promise<void> => {
  await p.goto(`/companies?q=${encodeURIComponent(name)}`);
  await main(p).getByRole('link', { name, exact: true }).first().click();
  await expect(p.getByRole('heading', { name, level: 1 })).toBeVisible();
};

export const writeTo = async (p: Page, company: string): Promise<void> => {
  await openCompany(p, company);
  await main(p).getByRole('button', { name: 'Write message' }).click();
  // Whoever was contacted a moment ago is asked about first.
  const anyway = p.getByRole('button', { name: 'Contact them anyway' });
  await expect(p.getByLabel('Template').or(anyway)).toBeVisible();
  if (await anyway.isVisible()) await anyway.click();
  await p.getByLabel('Template').selectOption('First email');
  await expect(p.getByText('What will be sent')).toBeVisible();
};

/** The invented business, as a visitor sees it. */
export const INSIDE: Screen[] = [
  { name: 'today', url: '/', ready: 'Do this first' },
  { name: 'write', url: '/', ready: 'Do this first', open: (p) => p.getByRole('link', { name: 'Write what happened' }).click() },
  { name: 'example', url: '/', ready: 'Do this first', open: example },
  { name: 'companies', url: '/companies', ready: 'Moonrise Bakery' },
  { name: 'companies-nearest', url: '/companies?sort=nearest', ready: 'in the same area' },
  { name: 'company', url: '/companies', ready: 'Moonrise Bakery', open: (p) => openCompany(p, 'Moonrise Bakery') },
  { name: 'people', url: '/people', ready: 'Odette Marsh' },
  { name: 'deals', url: '/deals', ready: 'New deal' },
  { name: 'activity', url: '/activity', ready: 'Odette' },
  { name: 'team', url: '/team', ready: 'Latest from the team' },
  { name: 'settings', url: '/settings', ready: 'Demo: email is only pretend.' },
  { name: 'message', url: '/companies', ready: 'Moonrise Bakery', open: (p) => writeTo(p, 'Moonrise Bakery') },
  { name: 'question', url: '/companies', ready: 'Moonrise Bakery', open: async (p) => {
    await openCompany(p, 'Paper Fox Books');
    await main(p).getByRole('button', { name: 'Write message' }).click();
    await expect(p.getByText('Contact them anyway?')).toBeVisible();
  } },
  { name: 'invite-link', url: '/team', ready: 'Latest from the team', open: async (p) => {
    await p.getByRole('button', { name: 'Invite somebody' }).click();
    await p.getByRole('dialog').getByLabel(/^Their email/).fill(`guest-${crypto.randomUUID()}@example.test`);
    await p.getByRole('dialog').getByRole('button', { name: 'Make the link' }).click();
    await expect(p.getByRole('dialog').getByLabel('Link', { exact: true })).toBeVisible();
  } },
];
