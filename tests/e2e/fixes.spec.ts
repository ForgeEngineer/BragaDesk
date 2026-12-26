import { Page } from '@playwright/test';
import { Account, card, expect, isoDay, test } from './fixtures';

const box = (page: Page) => page.getByRole('main').getByRole('textbox', { name: 'What happened?' });
const log = (page: Page) => page.getByRole('dialog', { name: 'What happened?' });
const toasts = (page: Page) => page.locator('bd-toasts');
const items = <T>(account: Account, what: string) => account.get<{ items: T[] }>(`/${what}?pageSize=100`).then((p) => p.items);

/** Opens the normal form from Today, with a text in it. */
async function writeDown(page: Page, text: string): Promise<void> {
  await page.goto('/');
  await box(page).fill(text);
  await page.getByRole('main').getByRole('button', { name: 'Continue' }).click();
  await expect(log(page)).toBeVisible();
}

test('"Check now" on Today and on Activity: when it was, that it is looking, and what it found', async ({ page, account }) => {
  await account.useMailbox();
  const company = (await account.post('/companies', { name: 'Test Company', source: 7, email: 'ana@testcompany.example' })).id;
  await page.goto('/');
  const line = page.locator('bd-check-line');
  let go = (): void => undefined;
  const held = new Promise<void>((resolve) => (go = resolve));
  await page.route('**/mailbox/check', async (r) => { await held; await r.continue(); });
  await line.getByRole('button', { name: 'Check now' }).click();
  await expect(line).toContainText('Looking for new replies…');
  go();
  await expect(line).toContainText('No new replies · Last checked just now');

  await account.post('/emails', {
    key: crypto.randomUUID(), companyId: company, to: 'ana@testcompany.example', subject: 'Hello', body: 'Hi. [mail reply: Yes, call me]', includeFooter: true, followUp: false, evenIfRecent: true,
  });
  await page.goto('/activity');
  await line.getByRole('button', { name: 'Check now' }).click();
  await expect(line).toContainText('1 new reply · Last checked just now');
  await expect(page.getByRole('main')).toContainText('Yes, call me');
});

test('"Check now" without a mailbox says so and leads to Settings', async ({ page, account }) => {
  void account;
  await page.goto('/activity');
  await expect(page.locator('bd-check-line')).toContainText('Your mailbox is not connected');
  await page.locator('bd-check-line').getByRole('link', { name: 'Set it up' }).click();
  await expect(page).toHaveURL('/settings#email');
  await expect(card(page, 'Email')).toBeInViewport();
});

test('"What happened?" says where the text goes, where it was saved, and shows it', async ({ page, account }) => {
  const company = (await account.post('/companies', { name: 'Test Company', source: 7 })).id;
  await page.goto('/');
  await expect(page.getByRole('main')).toContainText("Write down a call, email or visit. You'll find it in Activity.");
  await writeDown(page, 'Asked for a price');
  await log(page).getByLabel('Company', { exact: true }).fill('Test');
  await log(page).getByRole('button', { name: /^Test Company/ }).click();

  // No type is chosen, and saving says what to pick.
  for (const type of ['Call', 'Email', 'LinkedIn', 'Meeting', 'Note']) await expect(log(page).getByRole('button', { name: type, exact: true })).toHaveAttribute('aria-pressed', 'false');
  await log(page).getByRole('button', { name: 'Save', exact: true }).click();
  await expect(log(page).getByRole('alert')).toHaveText('Pick what it was: Call, Email, LinkedIn, Meeting or Note.');
  await expect(log(page)).toContainText('Choose Note if you only want to write something down.');
  expect(await items(account, 'activities')).toEqual([]);
  await log(page).getByRole('button', { name: 'Call', exact: true }).click();
  await expect(log(page)).not.toContainText('Choose Note if');
  await log(page).getByRole('button', { name: 'Save', exact: true }).click();

  await expect(toasts(page)).toContainText('Saved to Test Company');
  await toasts(page).getByRole('button', { name: 'See it' }).click();
  await expect(page).toHaveURL(`/companies/${company}`);
  await expect(card(page, 'Timeline')).toContainText('Asked for a price');
});

test('the Call button already says it was a call', async ({ page, account }) => {
  await account.post('/companies', { name: 'Test Company', source: 7, phone: '704-555-0100', email: 'a@testcompany.example' });
  await page.goto('/companies');
  await page.getByRole('main').getByRole('link', { name: /^Call/ }).click();
  await expect(log(page).getByRole('button', { name: 'Call', exact: true })).toHaveAttribute('aria-pressed', 'true');
});

test('"Add a task" on Today: with nobody, then with somebody', async ({ page, account }) => {
  const company = (await account.post('/companies', { name: 'Test Company', source: 7 })).id;
  await account.post('/people', { name: 'Ana Ruiz', companyId: company, source: 7 });
  await page.goto('/');
  const form = page.getByRole('dialog', { name: 'Add a task' });
  await page.getByRole('button', { name: 'Add a task' }).click();
  await form.getByRole('button', { name: 'Save task' }).click();
  await expect(form.getByLabel(/^What to do/)).toBeFocused();
  await form.getByLabel(/^What to do/).fill('Renew the business license');
  await form.getByRole('button', { name: 'Save task' }).click();
  await expect(form).toHaveCount(0);
  await expect(page.getByRole('main')).toContainText('Renew the business license');

  await page.getByRole('button', { name: 'Add a task' }).click();
  await form.getByLabel(/^What to do/).fill('Send the photos');
  await form.getByLabel(/^When/).fill(isoDay(3));
  await form.getByLabel('Person', { exact: true }).fill('Ana');
  await form.getByRole('button', { name: /^Ana Ruiz/ }).click();
  await form.getByRole('button', { name: 'Save task' }).click();
  await expect(form).toHaveCount(0);
  const tasks = await items<{ title: string }>(account, 'tasks');
  expect(tasks).toHaveLength(2);
  expect(tasks).toContainEqual(expect.objectContaining({ title: 'Renew the business license', dueOn: isoDay(0), companyId: null, personId: null }));
  expect(tasks).toContainEqual(expect.objectContaining({ title: 'Send the photos', dueOn: isoDay(3), personName: 'Ana Ruiz' }));
});

test('not on the list yet: the person and the company are added right there, and my text stays', async ({ page, account }) => {
  const text = 'Dana wants two shelves';
  await writeDown(page, text);
  await log(page).getByLabel('Company', { exact: true }).fill('Bluebird Movers');
  await log(page).getByRole('button', { name: 'Add a company' }).click();
  const company = page.getByRole('dialog', { name: 'New company' });
  await expect(company.getByLabel(/^Company name/)).toHaveValue('Bluebird Movers');
  await company.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(company).toHaveCount(0);
  await expect(log(page)).toContainText('Bluebird Movers');
  await expect(log(page).getByRole('textbox', { name: 'What happened' })).toHaveValue(text);

  await log(page).getByLabel('Person', { exact: true }).fill('Dana Fields');
  await log(page).getByRole('button', { name: 'Add a person' }).click();
  const person = page.getByRole('dialog', { name: 'New person' });
  // Changed my mind: nothing is lost by closing it.
  await person.getByRole('button', { name: 'Close', exact: true }).click();
  if (await page.getByRole('dialog', { name: 'Close without saving?' }).isVisible()) await page.getByRole('button', { name: 'Close', exact: true }).last().click();
  await expect(log(page).getByRole('textbox', { name: 'What happened' })).toHaveValue(text);
  await log(page).getByRole('button', { name: 'Add a person' }).click();
  await person.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(person).toHaveCount(0);
  await expect(log(page)).toContainText('Dana Fields');

  await log(page).getByRole('button', { name: 'Meeting', exact: true }).click();
  await log(page).getByRole('button', { name: 'Save', exact: true }).click();
  await expect(log(page)).toHaveCount(0);
  expect(await items(account, 'activities')).toMatchObject([{ summary: text, companyName: 'Bluebird Movers', personName: 'Dana Fields' }]);

  // And a meeting is just a meeting.
  await page.goto('/activity');
  await expect(page.getByRole('main')).toContainText('Meeting');
  await expect(page.getByRole('main')).not.toContainText(/Meeting (from|with) (you|them)/);
});

test('"AI is off" leads to its help, over what I am typing', async ({ page, account }) => {
  void account;
  await page.goto('/');
  await box(page).fill('Half a sentence');
  await page.getByRole('main').getByRole('button', { name: 'How do I turn it on?' }).click();
  const help = page.getByRole('dialog', { name: 'Help', exact: true });
  await expect(help.getByRole('heading', { name: 'Turning on the AI' })).toBeVisible();
  await help.getByRole('button', { name: 'Close help' }).click();
  await expect(box(page)).toHaveValue('Half a sentence');
});
