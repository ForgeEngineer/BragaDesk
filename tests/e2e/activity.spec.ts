import { expect, isoDay, test } from './fixtures';

test('activity by day, with filters in the URL and import notes hidden until asked for', async ({ page, account }) => {
  await account.importSamples();
  const company = await account.companyId('Red Kite');
  const log = (type: number, direction: number, summary: string, day: number, more = {}) =>
    account.post('/activities', { type, direction, summary, companyId: company, occurredUtc: `${isoDay(day)}T17:00:00Z`, ...more });
  const deal = await account.post('/deals', { title: 'Shop sign', companyId: company });
  await log(1, 1, 'Called about the sign', -1, { dealId: deal.id });
  await log(2, 2, 'They wrote back', -3);
  // 11:30 at night in New York is already the next day in UTC and in this browser.
  await account.post('/activities', { type: 4, direction: 3, summary: 'Late note', companyId: company, occurredUtc: `${isoDay(-1)}T04:30:00Z` });

  await page.goto('/');
  await page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Activity' }).click();
  const main = page.getByRole('main');
  const entries = main.locator('li[bd-activity]');
  await expect(entries).toHaveCount(3);
  await expect(main.getByRole('heading', { level: 2 }).first()).toHaveText('Yesterday');
  await expect(main.getByRole('heading', { level: 2 })).toHaveCount(3);
  await expect(main.getByRole('region').nth(1)).toContainText('Late note');
  await expect(entries.first().getByRole('link', { name: 'Red Kite Auto Repair' })).toBeVisible();
  await expect(entries.first().getByRole('link', { name: 'Shop sign' })).toHaveAttribute('href', `/deals/${deal.id}`);

  await page.getByLabel('Show import notes').check();
  await expect(page).toHaveURL('/activity?imported=true');
  await expect(entries).toHaveCount(15);
  await expect(main).toContainText('from the import');
  await page.getByLabel('Show import notes').uncheck();
  await expect(entries).toHaveCount(3);

  await page.getByRole('combobox', { name: 'What', exact: true }).selectOption('Email');
  await expect(entries).toHaveText([/They wrote back/]);
  await page.getByLabel('Who contacted whom').selectOption('I contacted them');
  await expect(page).toHaveURL('/activity?type=2&direction=1');
  await expect(main).toContainText('Nothing matches.');
  await page.getByRole('button', { name: 'Clear the filters' }).click();
  await page.getByLabel('From', { exact: true }).fill(isoDay(-1));
  await page.getByLabel('To', { exact: true }).fill(isoDay(-1));
  await page.getByLabel('To', { exact: true }).blur();
  await expect(page).toHaveURL(`/activity?from=${isoDay(-1)}&to=${isoDay(-1)}`);
  await expect(entries).toHaveText([/Called about the sign/]);

  await entries.getByRole('button', { name: /^Delete Call/ }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click();
  await expect(entries).toHaveCount(0);
});
