import { readFileSync } from 'node:fs';
import { Account, card, expect, openMenu, row, test } from './fixtures';
import { EXAMPLE_FILE, SHEETS_FILE, STRANGE_FILE, chooseFiles, column, matchStrange } from './lists';

const companies = async (account: Account): Promise<number> => (await account.get<{ totalCount: number }>('/companies')).totalCount;

test('from the empty list: download the example file, import it, see the new companies', async ({ page, account }) => {
  await page.goto('/companies');
  await page.getByRole('link', { name: 'Import a list' }).click();
  await expect(page).toHaveURL('/companies/import');
  await expect(page).toHaveTitle(/^Import companies/);

  await expect(page.getByText('A file has at most 2,000 lines and 5 MB.')).toBeVisible();
  const [download] = await Promise.all([page.waitForEvent('download'), page.getByRole('link', { name: 'Download an example file' }).click()]);
  expect(download.suggestedFilename()).toBe('import-example.xlsx');
  expect(readFileSync(await download.path())).toEqual(readFileSync(EXAMPLE_FILE));

  await chooseFiles(page, { name: download.suggestedFilename(), mimeType: 'application/octet-stream', buffer: readFileSync(await download.path()) });
  await expect(page.getByRole('heading', { name: '2. What is in each column?' })).toBeFocused();
  await page.getByRole('textbox', { name: 'Tag for every company in this file' }).fill('Example list');
  await page.getByRole('button', { name: 'Check the list' }).click();
  await expect(page.getByText('Nothing is saved yet.')).toBeVisible();
  await expect(page.getByText(/^5 companies and \d+ people will be added\.$/)).toBeVisible();
  expect(await companies(account)).toBe(0);

  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByText(/^5 companies and \d+ people were added\.$/)).toBeVisible();
  expect(await companies(account)).toBe(5);

  // An older company is not among the new ones.
  await account.post('/companies', { name: 'Older Company', source: 7 });
  await page.getByRole('button', { name: 'See the new companies' }).click();
  await expect(page.getByText('Only the companies you just imported.')).toBeVisible();
  const rows = page.getByRole('list', { name: 'Companies' }).getByRole('listitem');
  await expect(rows).toHaveCount(5);
  await expect(page.getByRole('combobox', { name: 'Filter by tag' }).getByRole('option', { name: 'example list (5)' })).toBeAttached();
  await page.getByRole('button', { name: 'Show all companies' }).click();
  await expect(rows).toHaveCount(6);
  await expect(page).toHaveURL('/companies');

  // The same list again: nothing new, and nothing to press.
  await page.getByRole('link', { name: 'Import', exact: true }).click();
  await chooseFiles(page, EXAMPLE_FILE);
  await page.getByRole('button', { name: 'Check the list' }).click();
  await expect(page.getByRole('heading', { name: 'Already in your list (5)' })).toBeVisible();
  await expect(page.getByText('There is nothing new to import.')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Import', exact: true })).toHaveCount(0);
});

test('strange column names, matched by hand; the errors are downloaded, fixed and imported', async ({ page, account, watch }) => {
  await page.goto('/companies/import');
  await chooseFiles(page, STRANGE_FILE);
  await expect(column(page, 'Cell').locator('option:checked')).toHaveText('Person phone');
  await expect(column(page, 'Last').locator('option:checked')).toHaveText('Person name');
  await expect(column(page, 'Web page').locator('option:checked')).toHaveText('Website');
  await expect(column(page, 'Remarks').locator('option:checked')).toHaveText('Note');
  await expect(column(page, 'Fax').locator('option:checked')).toHaveText('Note');

  // Without a company the server refuses, and says it in plain words.
  watch.expect(422, /import\/companies\/preview/);
  await column(page, 'Who we work for').selectOption("Don't import");
  await page.getByRole('button', { name: 'Check the list' }).click();
  await expect(page.getByRole('alert')).toContainText('Choose which column has the name of the company.');
  await matchStrange(page);
  await page.getByRole('button', { name: 'Check the list' }).click();

  const file = card(page, STRANGE_FILE.name);
  await expect(file.getByText('2 companies and 1 person will be added.')).toBeVisible();
  await expect(file.getByRole('heading', { name: 'Rows with errors (2)' })).toBeVisible();
  await expect(file.getByRole('listitem').filter({ hasText: 'Row 3: Quiet Harbor Kayaks' })).toContainText('email');
  await expect(file.getByRole('listitem').filter({ hasText: 'Row 4' })).toContainText('Company is empty.');
  await expect(file.getByRole('heading', { name: 'More than once in this file (1)' })).toBeVisible();

  // Back keeps what was chosen.
  await page.getByRole('button', { name: 'Back to the columns' }).click();
  await expect(column(page, 'Who we work for').locator('option:checked')).toHaveText('Company');
  await page.getByRole('button', { name: 'Check the list' }).click();
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(file.getByText('2 companies and 1 person were added.')).toBeVisible();

  const [download] = await Promise.all([page.waitForEvent('download'), file.getByRole('button', { name: 'Download the rows with errors' }).click()]);
  expect(download.suggestedFilename()).toBe('my customers 2026-to-fix.csv');
  const errors = readFileSync(await download.path(), 'utf8');
  expect(errors.split('\r\n')[0]).toContain('What to fix');
  expect(errors).toContain('Quiet Harbor Kayaks');
  expect(errors).not.toContain('Plum Street');

  await page.getByRole('button', { name: 'Import another list' }).click();
  await chooseFiles(page, { name: 'fixed.csv', mimeType: 'text/csv', buffer: Buffer.from(errors.replace('not an address', 'ben@quietharbor.example')) });
  await matchStrange(page);
  await expect(column(page, 'What to fix').locator('option:checked')).toHaveText("Don't import");
  await page.getByRole('button', { name: 'Check the list' }).click();
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByText('1 company and 1 person were added.')).toBeVisible();
  await page.getByRole('button', { name: 'See the new companies' }).click();
  await expect(row(page, 'Quiet Harbor Kayaks')).toBeVisible();
  const { items } = await account.get<{ items: { name: string; email: string; phone: string }[] }>('/people?search=Tully');
  expect(items[0]).toMatchObject({ name: 'Ben Tully', email: 'ben@quietharbor.example', phone: '704-555-0123' });
});

test('two files dropped at once, one with several sheets; a file that is no list stays out', async ({ page, account, watch }) => {
  await page.goto('/companies/import');
  const files = [
    { name: 'sheets.xlsx', data: readFileSync(SHEETS_FILE).toString('base64') },
    { name: 'broken.xlsx', data: Buffer.from('not a spreadsheet').toString('base64') },
    { name: 'mine.csv', data: STRANGE_FILE.buffer.toString('base64') },
  ];
  watch.expect(422, /import\/companies\/columns/);
  await expect(page.getByRole('button', { name: 'Choose files' })).toBeVisible();
  await page.evaluate((all) => {
    const data = new DataTransfer();
    for (const f of all) data.items.add(new File([Uint8Array.from(atob(f.data), (c) => c.charCodeAt(0))], f.name));
    document.querySelector('.drop')!.dispatchEvent(new DragEvent('drop', { bubbles: true, cancelable: true, dataTransfer: data }));
  }, files);

  const sheets = card(page, 'sheets.xlsx');
  await expect(sheets.getByRole('combobox', { name: 'Sheet', exact: true })).toBeVisible();
  await expect(sheets.getByRole('combobox', { name: 'Sheet', exact: true }).locator('option:checked')).toHaveText('All');
  await expect(sheets.getByText('We chose “All” because')).toBeVisible();
  await expect(card(page, 'broken.xlsx').getByRole('alert')).toBeVisible();
  await page.getByRole('button', { name: 'Remove broken.xlsx' }).click();

  const other = (await sheets.getByRole('combobox', { name: 'Sheet', exact: true }).locator('option').allTextContents()).find((s) => s !== 'All')!;
  await sheets.getByRole('combobox', { name: 'Sheet', exact: true }).selectOption({ label: other });
  await expect(sheets.getByText('Only one sheet is imported at a time.')).toBeVisible();
  await sheets.getByRole('combobox', { name: 'Sheet', exact: true }).selectOption({ label: 'All' });
  await expect(sheets.getByText('We chose “All” because')).toBeVisible();

  const mine = card(page, 'mine.csv');
  await mine.getByRole('combobox', { name: /^Who we work for / }).selectOption('Company');
  await page.getByRole('button', { name: 'Check the list' }).click();
  await expect(page.getByText('A company that is in more than one file is added once.')).toBeVisible();
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Done' })).toBeVisible();
  const added = await companies(account);
  await page.getByRole('button', { name: 'See the new companies' }).click();
  await expect(page.getByRole('list', { name: 'Companies' }).getByRole('listitem')).toHaveCount(added);
});

test('a lost connection while importing: try again, and nothing is there twice', async ({ page, account, watch }) => {
  await page.goto('/companies/import');
  await chooseFiles(page, EXAMPLE_FILE);
  await page.getByRole('button', { name: 'Check the list' }).click();
  watch.expect(503, /confirm/);
  // It arrived and was saved, but the answer got lost.
  await page.route('**/import/companies/confirm', async (route) => {
    await route.fetch();
    await route.fulfill({ status: 503, body: '' });
  }, { times: 1 });
  await page.getByRole('button', { name: 'Import', exact: true }).click();
  await expect(page.getByText('You can safely try again.')).toBeVisible();
  await page.getByRole('button', { name: 'Try again' }).click();
  await expect(page.getByRole('heading', { name: 'Already in your list (5)' })).toBeVisible();
  expect(await companies(account)).toBe(5);
});

test('the About page says who made it, the version and the license', async ({ page, account }) => {
  void account;
  await page.goto('/');
  await openMenu(page);
  await page.getByRole('link', { name: 'About' }).click();
  await expect(page).toHaveURL('/about');
  const about = page.getByRole('main');
  await expect(about.getByText('BragaDesk. Created by Luis Bragagnolo, Software Engineer & Cloud Architect.')).toBeVisible();
  await expect(about.getByText(/^Version \d+\.\d+\.\d+$/)).toBeVisible();
  await expect(about.getByRole('link', { name: 'GitHub' })).toHaveAttribute('href', 'https://github.com/ForgeEngineer/BragaDesk');
  await expect(about.getByRole('link', { name: 'luisbragagnolo.com' })).toHaveAttribute('href', 'https://luisbragagnolo.com');
  await expect(about.getByRole('link', { name: /^Read the license/ })).toHaveAttribute('href', 'https://polyformproject.org/licenses/shield/1.0.0');
  await expect(about.getByText('It comes as it is, without warranty. You use it at your own risk.', { exact: true })).toBeVisible();
  await expect(about.getByText('Required Notice: Copyright 2026 Luis Bragagnolo (https://github.com/ForgeEngineer)')).toBeVisible();
});
