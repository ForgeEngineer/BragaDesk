import { Page } from '@playwright/test';
import { Account, card, dayLabel, expect, expectCount, isoDay, row, test, view } from './fixtures';

const column = (page: Page, stage: string) => page.getByRole('region', { name: stage, exact: true });
const dialog = (page: Page) => page.getByRole('dialog');

/** A phone shows one stage at a time. */
async function look(page: Page, stage: string, phone: boolean): Promise<void> {
  if (phone) await page.getByRole('group', { name: 'Stage' }).getByRole('button', { name: new RegExp(`^${stage}`) }).click();
}

async function expectColumn(page: Page, stage: string, phone: boolean, count: number, total: string): Promise<void> {
  await look(page, stage, phone);
  await expect(column(page, stage).getByRole('heading', { level: 2 })).toHaveText(new RegExp(`^${stage}\\s*${count}$`));
  await expect(column(page, stage).locator('.total')).toHaveText(total);
}

test('a deal from start to customer: create, next step, move, win, mark as customer', async ({ page, account, isMobile }) => {
  const acme = await account.post('/companies', { name: 'Acme', source: 7 });
  await account.post('/deals', { title: 'Old deal', companyId: acme.id, value: 100 });
  await page.goto('/deals');
  await page.getByRole('button', { name: 'New deal' }).click();
  await dialog(page).getByRole('button', { name: 'Save' }).click();
  await expect(dialog(page)).toContainText('Write what the deal is about.');
  await expect(dialog(page)).toContainText('Choose who the deal is with.');
  await expect(dialog(page).getByLabel('What the deal is about')).toBeFocused();
  await dialog(page).getByLabel('What the deal is about').fill('New website');
  await dialog(page).getByRole('textbox', { name: 'Company' }).fill('acm');
  await dialog(page).getByRole('button', { name: 'Acme' }).click();
  await dialog(page).getByLabel('Value in dollars').fill('4.800');
  await dialog(page).getByRole('button', { name: 'Save' }).click();
  await expect(dialog(page)).toContainText('Write an amount like 4800');
  await dialog(page).getByLabel('Value in dollars').fill('$4,800.50');
  await dialog(page).getByLabel('Quote expires on').fill(isoDay(0));
  await dialog(page).getByLabel('Link to the proposal').fill('https://proposals.example/acme');
  await dialog(page).getByRole('button', { name: 'Save' }).click();
  await expect(dialog(page)).toHaveCount(0);

  await expectColumn(page, 'New', isMobile, 2, '$4,900.50');
  const deal = page.getByRole('listitem').filter({ hasText: 'New website' });
  await expect(deal).toContainText('Acme');
  await expect(deal).toContainText('$4,800.50');
  await expect(deal.getByText('Expires today')).toHaveClass(/bd-urgent/);

  // The warning goes once there is something to do.
  await expect(deal).toContainText('No next step');
  await deal.getByRole('button', { name: /^Add one/ }).click();
  await dialog(page).getByLabel('What to do').fill('Send the quote');
  await dialog(page).getByLabel('When').fill(isoDay(3));
  await dialog(page).getByRole('button', { name: 'Add' }).click();
  await expect(deal).toContainText(`Next: Send the quote · ${dayLabel(3)}`);
  await expect(deal).not.toContainText('No next step');

  const move = async (to: string): Promise<void> => {
    await deal.getByRole('button', { name: 'Move to: New website' }).click();
    await deal.getByRole('button', { name: to, exact: true }).click();
  };
  await move('Contacted');
  await expectColumn(page, 'New', isMobile, 1, '$100');
  await expectColumn(page, 'Contacted', isMobile, 1, '$4,800.50');
  if (isMobile) await move('Proposal sent');
  else await deal.dragTo(column(page, 'Proposal sent'));
  await expectColumn(page, 'Contacted', isMobile, 0, '$0');
  await expectColumn(page, 'Proposal sent', isMobile, 1, '$4,800.50');
  await page.reload();
  await expectColumn(page, 'Proposal sent', isMobile, 1, '$4,800.50');

  await move('Won');
  await expect(dialog(page)).toContainText('Mark Acme as a customer?');
  expect((await account.get<{ company: { status: number } }>(`/companies/${acme.id}`)).company.status).toBe(1); // never silently
  await dialog(page).getByRole('button', { name: 'Mark as customer' }).click();
  await expect(page.getByText('Acme is now a customer.')).toBeVisible();
  await expectColumn(page, 'Won', isMobile, 1, '$4,800.50');
  await expect(column(page, 'Won')).toContainText('Last 30 days');
  await page.goto('/companies');
  await view(page, 'Customers').click();
  await expectCount(page, 'Customers', 1);
  await expect(row(page, 'Acme')).toBeVisible();
});

test('a move the server refuses puts the card back and says why', async ({ page, account, watch, isMobile }) => {
  const acme = await account.post('/companies', { name: 'Acme', source: 7, status: 2 });
  const { id } = await account.post('/deals', { title: 'Shop sign', companyId: acme.id, value: 50 });
  await page.goto('/deals');
  await page.route(/\/stage$/, async (r) => { await new Promise((f) => setTimeout(f, 300)); await r.fulfill({ status: 500, json: {} }); });
  watch.expect(500, /\/stage$/);
  const deal = page.getByRole('listitem').filter({ hasText: 'Shop sign' });
  await deal.getByRole('button', { name: /^Move to/ }).click();
  await deal.getByRole('button', { name: 'Meeting' }).click();
  await expect(page.getByText('“Shop sign” was not moved.')).toBeVisible();
  await expectColumn(page, 'New', isMobile, 1, '$50');
  await page.unroute(/\/stage$/);

  // Won in another window meanwhile: refused, explained, and the board catches up.
  await account.post(`/deals/${id}/won`, {});
  watch.expect(409, /\/stage$/);
  await deal.getByRole('button', { name: /^Move to/ }).click();
  await deal.getByRole('button', { name: 'Meeting' }).click();
  await expect(page.getByText('This deal is Won. Reopen it first.')).toBeVisible();
  await expectColumn(page, 'Won', isMobile, 1, '$50');
});

test('totals say what is missing, more cards on demand, and Lost behind a filter', async ({ page, account, isMobile }) => {
  test.slow();
  const acme = await account.post('/companies', { name: 'Acme', source: 7 });
  const add = (title: string, more = {}) => account.post('/deals', { title, companyId: acme.id, ...more });
  for (let i = 0; i < 22; i++) await add(`Deal ${i}`, i < 2 ? {} : { value: 10 });
  const lost = await add('Gone', { value: 7777 });
  await account.post(`/deals/${lost.id}/lost`, { reason: 'Too expensive' });
  await page.goto('/deals');
  await expectColumn(page, 'New', isMobile, 22, '$200');
  await expect(column(page, 'New')).toContainText('2 without a value');
  await expect(column(page, 'New').getByRole('listitem')).toHaveCount(20);
  await column(page, 'New').getByRole('button', { name: 'Show more' }).click();
  await expect(column(page, 'New').getByRole('listitem')).toHaveCount(22);
  await expect(page.getByText('Gone')).toHaveCount(0);

  await page.getByRole('group', { name: 'Show', exact: true }).getByRole('button', { name: 'Lost' }).click();
  await expect(page).toHaveURL('/deals?show=lost');
  await expect(page.getByRole('list', { name: 'Lost deals' })).toContainText('Too expensive');
  await page.getByRole('button', { name: 'Reopen: Gone' }).click();
  await page.getByRole('button', { name: 'Contacted' }).click();
  await expect(page.getByText('No lost deals.')).toBeVisible();
  await page.goBack();
  await expectColumn(page, 'Contacted', isMobile, 1, '$7,777');
});

test('the deal page: from a company, edit, log, lose with a reason, reopen, win, delete', async ({ page, account }) => {
  const acme = await account.post('/companies', { name: 'Acme', source: 7 });
  const ana = await account.post('/people', { name: 'Ana Ruiz', companyId: acme.id, source: 7 });
  await page.goto(`/people/${ana.id}`);
  await card(page, 'Deals').getByRole('button', { name: 'New deal' }).click();
  await expect(dialog(page)).toContainText('Ana Ruiz');
  await expect(dialog(page)).toContainText('Acme'); // their company comes along
  await dialog(page).getByRole('button', { name: 'Cancel' }).click();

  await page.goto(`/companies/${acme.id}`);
  await card(page, 'Deals').getByRole('button', { name: 'New deal' }).click();
  await dialog(page).getByLabel('What the deal is about').fill('Yard signs');
  await dialog(page).getByRole('button', { name: 'Save' }).click();
  await card(page, 'Deals').getByRole('link', { name: 'Yard signs' }).click();
  await expect(page.getByRole('heading', { name: 'Yard signs', level: 1 })).toBeVisible();

  await page.getByRole('button', { name: 'Edit' }).click();
  await dialog(page).getByRole('textbox', { name: 'Person' }).fill('ana');
  await dialog(page).getByRole('button', { name: /^Ana Ruiz/ }).click();
  await dialog(page).getByLabel('Link to the proposal').fill('https://proposals.example/signs');
  await dialog(page).getByLabel('Expected to close on').fill(isoDay(5));
  await dialog(page).getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('link', { name: 'Ana Ruiz' })).toBeVisible();
  const proposal = card(page, 'Details').getByRole('link', { name: 'proposals.example/signs' });
  await expect(proposal).toHaveAttribute('target', '_blank');
  await expect(proposal).toHaveAttribute('rel', 'noopener noreferrer');

  await page.getByRole('button', { name: 'What happened?' }).click();
  await dialog(page).getByRole('button', { name: 'Call', exact: true }).click();
  await dialog(page).getByRole('button', { name: 'Called, no answer' }).click();
  await expect(card(page, 'Timeline')).toContainText('Called, no answer');
  await expect(card(page, 'Tasks')).toContainText('Follow up with Ana Ruiz');

  await page.getByRole('button', { name: 'Mark lost' }).click();
  await dialog(page).getByLabel('Why was it lost?').fill('Went with a friend');
  await dialog(page).getByRole('button', { name: 'Mark as lost' }).click();
  await expect(page.getByText('Went with a friend')).toBeVisible();
  await page.getByRole('button', { name: 'Reopen' }).click();
  await page.getByRole('button', { name: 'Meeting' }).click();
  await expect(page.getByRole('combobox', { name: 'Stage' })).toHaveValue(/3/);

  await page.getByRole('button', { name: 'Mark won' }).click();
  await dialog(page).getByRole('button', { name: 'Not now' }).click();
  await expect(page.getByText('Acme is still listed as a lead.')).toBeVisible();
  await page.getByRole('button', { name: 'Mark as customer' }).click();
  await expect(page.getByText('Acme is still listed as a lead.')).toHaveCount(0);

  await page.getByRole('button', { name: 'Delete deal' }).click();
  await dialog(page).getByRole('button', { name: 'Delete deal' }).click();
  await expect(page).toHaveURL('/deals');
});

test('keyboard only: open a card menu, move the deal, and the focus follows it @desktop', async ({ page, account }) => {
  const acme = await account.post('/companies', { name: 'Acme', source: 7 });
  await account.post('/deals', { title: 'Shop sign', companyId: acme.id });
  await page.goto('/deals');
  await page.getByRole('link', { name: 'Shop sign' }).focus();
  await page.keyboard.press('Tab'); // Add one
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Move to: Shop sign' })).toBeFocused();
  await page.keyboard.press('Enter');
  await page.keyboard.press('Tab');
  await expect(page.getByRole('button', { name: 'Contacted', exact: true })).toBeFocused();
  await page.keyboard.press('Enter');
  await expect(column(page, 'Contacted').getByRole('link', { name: 'Shop sign' })).toBeFocused();
});

test('keyboard only: Tab right after Enter goes into the menu, however slow the page is @desktop', async ({ page, account }) => {
  const acme = await account.post('/companies', { name: 'Acme', source: 7 });
  await account.post('/deals', { title: 'Shop sign', companyId: acme.id });
  await page.goto('/deals');
  await page.getByRole('button', { name: 'Move to: Shop sign' }).focus();
  // Both keys are pressed while the page is busy, so the second one is already waiting when the first is handled.
  await page.evaluate(() => void setTimeout(() => { for (const end = performance.now() + 600; performance.now() < end;); }));
  await Promise.all([page.keyboard.press('Enter'), page.keyboard.press('Tab')]);
  await expect(page.getByRole('button', { name: 'Contacted', exact: true })).toBeFocused();
});

test("another account's deal does not open", async ({ page, account, watch, playwright }) => {
  void account;
  const http = await playwright.request.newContext({ baseURL: process.env['BD_E2E_ORIGIN'], ignoreHTTPSErrors: true });
  const stranger = await new Account(http).register('Someone Else', 'Other Co');
  const theirs = await stranger.post('/companies', { name: 'Secret Co', source: 7 });
  const deal = await stranger.post('/deals', { title: 'Secret deal', companyId: theirs.id });
  watch.expect(404, new RegExp(deal.id));
  await page.goto(`/deals/${deal.id}`);
  await expect(page.getByRole('heading', { name: "We can't find this deal" })).toBeVisible();
  await expect(page.getByText('Secret')).toHaveCount(0);
  await http.dispose();
});
