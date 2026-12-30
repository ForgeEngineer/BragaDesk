import { Page } from '@playwright/test';
import { card, expect, row, test } from './fixtures';
import { chooseFiles, column } from './lists';
import { nearAndFar, startFrom } from './screens';

// "Nearest first". The cities are real, everything else is invented.
const names = (page: Page, list: string): Promise<string[]> =>
  page.getByRole('list', { name: list }).getByRole('listitem').evaluateAll((rows) => rows.map((r) => r.querySelector('a')!.textContent!.trim()));
const order = (page: Page) => page.getByRole('combobox', { name: /^(Order|Sort)/ });
const main = (page: Page) => page.getByRole('main');
const FROM_CHARLOTTE = ['Cobblewick', 'Elm Street Framing', 'Amber Mill Works', 'Bluebird Movers', 'Dovetail Studio'];

test('without a starting place the order explains itself, and leads to Settings and back', async ({ page, account, watch }) => {
  watch.expect(422, /\/account\/settings$/); // a place that isn't found
  await nearAndFar(account);
  await page.goto('/companies');
  await order(page).selectOption('Nearest first');
  await expect(page).toHaveURL('/companies?sort=nearest');
  await expect(main(page)).toContainText('Where do you start from?');
  await expect(main(page)).not.toContainText(/about \d+ miles/);
  await main(page).getByRole('link', { name: 'Say where you start from' }).click();
  await expect(page).toHaveURL('/settings#startingPlace');
  const start = card(page, 'Account').getByLabel('Where you start from', { exact: true });
  await expect(start).toBeInViewport();

  await start.fill('Nowhere Town, NC');
  await card(page, 'Account').getByRole('button', { name: 'Save account' }).click();
  await expect(start).toHaveAttribute('aria-invalid', 'true');
  await expect(start).toBeFocused();
  await start.fill('Charlotte, NC');
  await card(page, 'Account').getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  await page.goto('/companies?sort=nearest');
  await expect.poll(() => names(page, 'Companies')).toEqual(FROM_CHARLOTTE);
});

test('companies: the nearest first with their miles, the others last, and how to see those', async ({ page, account }) => {
  await nearAndFar(account);
  await startFrom(account);
  await page.goto('/companies');
  await order(page).selectOption('Nearest first');
  await expect.poll(() => names(page, 'Companies')).toEqual(FROM_CHARLOTTE);
  await expect(row(page, 'Cobblewick')).toContainText(/about 1\d miles/);
  await expect(row(page, 'Amber Mill Works')).toContainText(/about 1[23]\d miles/);
  await expect(row(page, 'Bluebird Movers')).not.toContainText('mile');
  await expect(main(page)).toContainText('2 companies have no distance and come last.');

  await main(page).getByRole('button', { name: 'Show them' }).click();
  await expect(page).toHaveURL('/companies?sort=nearest&place=missing');
  await expect.poll(() => names(page, 'Companies')).toEqual(['Bluebird Movers', 'Dovetail Studio']);

  // A ZIP code is added, and the company moves up by itself.
  await row(page, 'Dovetail Studio').getByRole('link', { name: 'Dovetail Studio', exact: true }).click();
  await main(page).getByRole('button', { name: /^Edit/ }).first().click();
  await page.getByRole('dialog').getByLabel('ZIP code').fill('28120-1234');
  await page.getByRole('dialog').getByRole('button', { name: 'Save', exact: true }).click();
  await expect(main(page)).toContainText('28120-1234');
  await expect(main(page)).toContainText(/about 1\d miles/);
  await page.goBack();
  await expect.poll(() => names(page, 'Companies')).toEqual(['Bluebird Movers']);
  await main(page).getByRole('button', { name: 'Show all companies' }).click();
  await expect.poll(() => names(page, 'Companies').then((n) => n.indexOf('Dovetail Studio'))).toBeLessThan(2);

  // Another start turns the list around.
  await startFrom(account, { startingPlace: 'Raleigh, NC' });
  await page.reload();
  await expect.poll(() => names(page, 'Companies').then((n) => n[0])).toBe('Amber Mill Works');
  await expect(row(page, 'Amber Mill Works')).toContainText('in the same area');
});

test('it works with the search, a filter and the second page', async ({ page, account }) => {
  await startFrom(account);
  // 30 companies; the odd ones are near, the even ones far.
  await Promise.all(Array.from({ length: 30 }, (_, i) => account.post('/companies', {
    name: `Shop ${String(i + 1).padStart(2, '0')}`, source: 7, state: 'NC', city: i % 2 ? 'Raleigh' : 'Belmont', phone: i < 4 ? '704-555-0100' : null,
  })));
  await page.goto('/companies?sort=nearest');
  await expect(row(page, 'Shop 01')).toBeVisible();
  const first = await names(page, 'Companies');
  await page.getByRole('button', { name: /Next/ }).click();
  await expect(page).toHaveURL(/page=2/);
  await expect(row(page, first[0])).toHaveCount(0);
  const all = [...first, ...(await names(page, 'Companies'))];
  expect(new Set(all).size).toBe(30);
  expect(all.map((n) => Number(n.slice(5)) % 2)).toEqual([...Array(15).fill(1), ...Array(15).fill(0)]);

  await page.goto('/companies?sort=nearest&reachable=true');
  await expect.poll(() => names(page, 'Companies')).toEqual(['Shop 01', 'Shop 03', 'Shop 02', 'Shop 04']);
  await page.goto('/companies?sort=nearest&q=shop%200');
  await expect.poll(() => names(page, 'Companies')).toEqual([1, 3, 5, 7, 9, 2, 4, 6, 8].map((n) => `Shop 0${n}`));
});

test('people: by their company, and those without one last', async ({ page, account }) => {
  const { near } = await nearAndFar(account);
  await account.post('/people', { name: 'Bo Far', companyId: await account.companyId('Amber Mill Works'), source: 7 });
  void near;
  await startFrom(account);
  await page.goto('/people');
  await order(page).selectOption('Nearest first');
  await expect.poll(() => names(page, 'People')).toEqual(['Odette Díaz', 'Bo Far', 'Ada Nowhere']);
  await expect(row(page, 'Odette Díaz')).toContainText(/about 1\d miles/);
  await expect(main(page)).toContainText('1 person has no distance and comes last.');
  await main(page).getByRole('button', { name: 'Show them' }).click();
  await expect.poll(() => names(page, 'People')).toEqual(['Ada Nowhere']);
  await page.goBack();
  await expect.poll(() => names(page, 'People').then((n) => n.length)).toBe(3);
});

test('Settings suggests the ZIP code of the address, and saves it only when I do', async ({ page, account }) => {
  await account.useProfile({ postalAddress: '12 Main St\nMapleton, NC 28001-1234' });
  const saved = () => account.get<{ startingPlace: string | null }>('/account/settings').then((s) => s.startingPlace);
  await page.goto('/settings');
  const form = card(page, 'Account');
  const start = form.getByLabel('Where you start from', { exact: true });
  await expect(start).toHaveValue('');
  const use = form.getByRole('button', { name: /^Use 28001.* from your postal address$/ });
  await expect(use).toBeVisible();
  expect(await saved()).toBeNull();
  await use.click();
  await expect(start).toHaveValue(/^28001/);
  await expect(use).toHaveCount(0);
  expect(await saved()).toBeNull();
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  expect(await saved()).toMatch(/^28001/);
});

test('Today: the new people as now, or the nearest first', async ({ page, account }) => {
  await nearAndFar(account);
  await startFrom(account);
  await account.put(`/companies/${await account.companyId('Cobblewick')}`, { name: 'Cobblewick', source: 7, city: 'Mt Holly', state: 'NC' }); // no phone: the hardest to reach
  const people = card(page, 'New people to contact');
  const at = (name: string) => people.innerText().then((t) => t.indexOf(name));
  await page.goto('/');
  await expect(people).toContainText('Cobblewick');
  expect(await at('Cobblewick')).toBeGreaterThan(await at('Amber Mill Works'));

  await page.goto('/settings');
  const form = card(page, 'Account');
  const choice = form.getByLabel('Order of the new people on Today');
  await expect(choice.locator('option:checked')).toHaveText('As now (best to contact first)');
  await choice.selectOption('Nearest first');
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  await page.goto('/');
  await expect(people).toContainText('Cobblewick');
  expect(await at('Cobblewick')).toBeLessThan(await at('Elm Street Framing'));
  expect(await at('Elm Street Framing')).toBeLessThan(await at('Amber Mill Works'));
  await expect(people).toContainText(/about 1\d miles/);
});

test('importing a list: a ZIP column fills the ZIP code', async ({ page, account }) => {
  await startFrom(account);
  await page.goto('/companies/import');
  const lines = ['Company,Zip,Town', 'Tin Lantern Pottery,2139,', 'Quiet Harbor Kayaks,28001-0042,'];
  await chooseFiles(page, { name: 'list.csv', mimeType: 'text/csv', buffer: Buffer.from(lines.join('\r\n')) });
  await expect(column(page, 'Zip').locator('option:checked')).toHaveText('ZIP code');
  await page.getByRole('button', { name: 'Check the list' }).click();
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Done' })).toBeVisible();
  await page.goto('/companies?sort=nearest');
  await expect.poll(() => names(page, 'Companies')).toEqual(['Quiet Harbor Kayaks', 'Tin Lantern Pottery']);
  await row(page, 'Tin Lantern Pottery').getByRole('link', { name: 'Tin Lantern Pottery', exact: true }).click();
  await expect(main(page)).toContainText('02139');
  await expect(main(page)).toContainText(/about 7\d\d miles/);
});

test('a member is told to ask a manager', async ({ ana }) => {
  await ana.page.goto('/companies?sort=nearest');
  await expect(main(ana.page)).toContainText('Ask a manager to fill in “Where you start from” in Settings.');
  await expect(main(ana.page).getByRole('link', { name: 'Say where you start from' })).toHaveCount(0);
});
