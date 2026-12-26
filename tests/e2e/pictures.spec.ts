import { Page } from '@playwright/test';
import { Account, expect, isoDay, test } from './fixtures';

// The pictures of the introduction (public/help) and of the README (docs/images): tools/e2e.ps1 -Pictures
// Everything in them is made up here. Never use a real company, person or address.
const INTRODUCTION = '../../src/BragaDesk.PWA/public/help';
const README = '../../docs/images';

const ago = (days: number): string => new Date(Date.now() - days * 86_400_000).toISOString();

async function sample(page: Page): Promise<{ bakery: string }> {
  const account = await new Account(page.request).register('Sam Rivera', 'Rivera Sign Shop');
  await account.notNew();
  await account.useProfile({ postalAddress: '100 Sample Street\nAnytown, NC 00000', whatWeDo: 'We make signs for small shops, and we put them up ourselves.', website: 'riverasigns.example' });
  await account.put('/mailbox', {
    fromName: 'Sam Rivera', emailAddress: 'sam@riverasigns.example', username: `sam-${crypto.randomUUID()}`, password: 'made-up secret',
    smtpHost: 'smtp.riverasigns.example', smtpPort: 465, imapHost: 'imap.riverasigns.example', imapPort: 993, saveCopy: true, dailyLimit: 20,
  });
  await account.post('/templates/starters', {});
  const company = async (name: string, more: object = {}): Promise<string> =>
    (await account.post('/companies', { name, source: 2, city: 'Anytown', industry: 'Shops', phone: '555-555-0110', ...more })).id;
  const person = async (name: string, companyId: string, more: object = {}): Promise<string> => {
    const { id } = await account.post('/people', { name, companyId, source: 2, title: 'Owner', phone: '555-555-0111', ...more });
    await account.put(`/companies/${companyId}/primary-contact`, { personId: id });
    return id;
  };

  const bakery = await company('Moonrise Bakery', { industry: 'Bakery', email: 'hello@moonrise.example', website: 'moonrise.example' });
  const nora = await person('Nora Bell', bakery, { email: 'nora@moonrise.example' });
  await account.post('/deals', { title: 'New sign for the front', companyId: bakery, personId: nora, stage: 4, value: 1800, expiresOn: isoDay(6) });
  await account.post('/tasks', { title: 'Measure the front window', dueOn: isoDay(2), companyId: bakery });
  await account.post('/emails', {
    key: crypto.randomUUID(), companyId: bakery, personId: nora, to: 'nora@moonrise.example', subject: 'Your new sign',
    body: 'Hi Nora,\n\nHere is the price for the sign we talked about.\n\n[mail reply: Looks great! Can you put it up before Friday?]', includeFooter: true, followUp: false, evenIfRecent: true,
  });
  await account.post('/mailbox/check', {});
  await account.put(`/companies/${bakery}/observation`, { text: 'The old sign over the door is hard to read at night.' });

  const books = await company('Paper Fox Books', { industry: 'Books' });
  await person('Leo Park', books);
  await account.post('/tasks', { title: 'Send two ideas for the door', dueOn: isoDay(0), companyId: books });
  await account.post('/deals', { title: 'Door lettering', companyId: books, stage: 3, value: 650 });
  const cafe = await company('Blue Kettle Cafe', { industry: 'Cafe' });
  await person('Ida Wren', cafe);
  await account.post('/activities', { type: 1, direction: 1, summary: 'Left a message about the menu board', companyId: cafe, occurredUtc: ago(9) });
  await account.post('/deals', { title: 'Menu board', companyId: cafe, stage: 2, value: 420 });
  const bikes = await company('Two Wheels Repair', { industry: 'Bikes' });
  await account.post('/deals', { title: 'Truck lettering', companyId: bikes, value: 980 });
  await account.post('/tasks', { title: 'Ask for a photo of the truck', dueOn: isoDay(4), companyId: bikes });
  for (const [name, industry] of [['Little Fern Florist', 'Flowers'], ['Sunny Side Pets', 'Pets'], ['Corner Tailor', 'Clothes']]) await company(name, { industry });
  return { bakery };
}

const ready = async (page: Page, text: string): Promise<void> => {
  await expect(page.getByText(text).filter({ visible: true }).first()).toBeVisible();
  await expect(page.getByRole('status', { name: 'Loading' })).toHaveCount(0);
  await page.evaluate(() => document.fonts.ready);
  await page.waitForLoadState('networkidle');
};

test.use({ baseURL: process.env['BD_E2E_ORIGIN'], timezoneId: 'America/New_York' });

test('pictures for the introduction and the README @desktop', async ({ browser }) => {
  test.setTimeout(120_000);
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1280, height: 800 }, serviceWorkers: 'block', deviceScaleFactor: 1 });
  await context.addInitScript(() => {
    localStorage.setItem('bd-session', '1');
    localStorage.setItem('bd-theme', 'light');
  });
  const page = await context.newPage();
  const { bakery } = await sample(page);
  const take = (path: string): Promise<Buffer> => page.screenshot({ path, animations: 'disabled' });
  const main = page.getByRole('main');

  await page.goto('/');
  await ready(page, 'Moonrise Bakery');
  await take(`${README}/today.png`);
  await page.goto('/companies');
  await ready(page, 'Blue Kettle Cafe');
  await take(`${README}/companies.png`);
  await page.goto('/deals');
  await ready(page, 'Menu board');
  await take(`${README}/deals.png`);
  await page.goto(`/companies/${bakery}`);
  await ready(page, 'Measure the front window');
  await take(`${README}/company.png`);
  await page.setViewportSize({ width: 1280, height: 1100 });
  await main.getByRole('button', { name: 'Write message' }).click();
  await page.getByLabel('Template').selectOption('First email');
  await ready(page, 'What will be sent');
  await take(`${README}/write-message.png`);

  // Small on the screen, so a narrow page: few words, large letters.
  await context.close();
  const small = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 720, height: 405 }, serviceWorkers: 'block', deviceScaleFactor: 2 });
  await small.addInitScript(() => {
    localStorage.setItem('bd-session', '1');
    localStorage.setItem('bd-theme', 'light');
  });
  const card = await small.newPage();
  await sample(card);
  const shoot = async (name: string, top?: ReturnType<Page['locator']>): Promise<void> => {
    if (top) await top.evaluate((e) => scrollTo(0, e.getBoundingClientRect().top + scrollY - 100));
    await card.screenshot({ path: `${INTRODUCTION}/${name}.png`, animations: 'disabled' });
  };
  await card.goto('/');
  await ready(card, 'Moonrise Bakery');
  await shoot('welcome');
  await shoot('today', card.getByRole('region', { name: 'Do this first' }));
  await card.goto('/companies');
  await ready(card, 'Blue Kettle Cafe');
  await shoot('companies', card.getByRole('link', { name: 'Blue Kettle Cafe' }));
  await card.goto('/');
  await ready(card, 'Moonrise Bakery');
  await card.getByRole('textbox', { name: 'What happened?' }).fill('Talked to Nora. She wants the sign before Friday.');
  await shoot('what-happened', card.getByRole('textbox', { name: 'What happened?' }));
  await card.goto('/activity');
  await ready(card, 'New messages');
  await shoot('replies', card.getByText('New messages').first());
});
