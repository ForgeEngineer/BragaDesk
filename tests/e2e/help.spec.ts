import { Page } from '@playwright/test';
import { expect, openMenu, test } from './fixtures';
import { emailScreens, fill, screens, show } from './screens';

const panel = (page: Page) => page.getByRole('dialog', { name: 'Help', exact: true });
const introduction = (page: Page) => page.locator('bd-introduction dialog');
const started = (page: Page) => page.getByRole('region', { name: 'Getting started' });

test.describe('the first time', () => {
  test.use({ newcomer: true });

  test('the introduction: five cards with pictures, forward and back, once', async ({ page, account }) => {
    void account;
    await page.goto('/');
    await expect(introduction(page)).toContainText('1 of 5');
    for (const at of [2, 3, 4, 5]) {
      await introduction(page).getByRole('button', { name: 'Next' }).click();
      await expect(introduction(page)).toContainText(`${at} of 5`);
      await expect.poll(() => introduction(page).getByRole('img').evaluate((i: HTMLImageElement) => i.complete && i.naturalWidth)).toBe(1440);
    }
    await introduction(page).getByRole('button', { name: 'Back' }).click();
    await expect(introduction(page)).toContainText('4 of 5');
    await introduction(page).getByRole('button', { name: 'Next' }).click();
    const kept = page.waitForResponse((r) => r.url().endsWith('/auth/me/welcome') && r.ok());
    await introduction(page).getByRole('button', { name: 'Start' }).click();
    await expect(introduction(page)).toHaveCount(0);
    await kept;
    await page.reload();
    await expect(started(page)).toBeVisible();
    await expect(introduction(page)).toHaveCount(0);
  });

  for (const how of ['Skip', 'Escape'] as const) test(`the introduction: put away with ${how}, and shown again from Help`, async ({ page, account }) => {
    void account;
    await page.goto('/');
    await expect(introduction(page)).toBeVisible();
    const kept = page.waitForResponse((r) => r.url().endsWith('/auth/me/welcome') && r.ok());
    if (how === 'Skip') await introduction(page).getByRole('button', { name: 'Skip' }).click();
    else await page.keyboard.press('Escape');
    await expect(introduction(page)).toHaveCount(0);
    await kept;
    await openMenu(page);
    await page.getByRole('link', { name: 'Help' }).click();
    await expect(page).toHaveURL('/help');
    await expect(introduction(page)).toHaveCount(0);
    await page.getByRole('button', { name: 'Show the introduction again' }).click();
    await expect(introduction(page)).toContainText('1 of 5');
    await introduction(page).getByRole('button', { name: 'Skip' }).click();
    await expect(introduction(page)).toHaveCount(0);
  });

  test('"Getting started" ticks itself after what was really done, then goes away', async ({ page, account }) => {
    test.setTimeout(60_000);
    await account.notNew([1]);
    await page.goto('/');
    const step = (name: string) => started(page).getByRole('listitem').filter({ hasText: name });
    await expect(started(page)).toContainText('0 of 5 done');

    // Opening the right place ticks nothing.
    await step('Your business name and address').getByRole('link', { name: 'Open Settings' }).click();
    await expect(page).toHaveURL('/settings#postalAddress');
    await expect(page.getByLabel('Postal address')).toBeInViewport();
    await page.goto('/');
    await expect(started(page)).toContainText('0 of 5 done');
    await step('Your business name and address').getByRole('link').click();
    await page.getByLabel('Postal address').fill('100 Sample Street\nAnytown, NC 00000');
    await page.getByRole('button', { name: 'Save account' }).click();
    await expect(page.getByText('Account saved.')).toBeVisible();
    await page.goto('/');
    await expect(started(page)).toContainText('1 of 5 done');
    await expect(step('Your business name and address')).toContainText('(done)');

    await step('Connect your mailbox').getByRole('link', { name: 'Connect' }).click();
    await expect(page).toHaveURL('/settings#email');
    await account.useMailbox();
    await page.goto('/');
    await expect(started(page)).toContainText('2 of 5 done');

    // The starters alone don't count: somebody has to look at one and save it.
    await account.post('/templates/starters', {});
    await page.goto('/');
    await expect(started(page)).toContainText('2 of 5 done');
    await step('Check your first email template').getByRole('link').click();
    await expect(page).toHaveURL('/settings#templates');
    await page.getByRole('button', { name: 'Edit: First email' }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Save template' }).click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
    await page.goto('/');
    await expect(started(page)).toContainText('3 of 5 done');

    await step('Add or import a company').getByRole('button', { name: 'Add a company' }).click();
    await page.getByLabel(/^Company name/).fill('Test Company');
    await page.getByRole('dialog').getByRole('button', { name: 'Save', exact: true }).click();
    await expect(started(page)).toContainText('4 of 5 done');

    // The last one, from the box on the same page: the list is finished and gone, for good.
    await page.getByRole('main').getByRole('textbox', { name: 'What happened?' }).fill('Talked about shelves');
    await page.getByRole('main').getByRole('button', { name: 'Continue' }).click();
    const dialog = page.getByRole('dialog', { name: 'What happened?' });
    await dialog.getByLabel('Company', { exact: true }).fill('Test');
    await dialog.getByRole('button', { name: /^Test Company/ }).click();
    await dialog.getByRole('button', { name: 'Call', exact: true }).click();
    const kept = page.waitForResponse((r) => r.url().endsWith('/auth/me/welcome') && r.ok());
    await dialog.getByRole('button', { name: 'Save', exact: true }).click();
    await expect(page.locator('bd-toasts')).toContainText('Getting started is done.');
    await expect(started(page)).toHaveCount(0);
    await kept;
    await page.reload();
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(started(page)).toHaveCount(0);
  });

  test('"Hide this" puts "Getting started" away for good', async ({ page, account }) => {
    await account.notNew([1]);
    await page.goto('/');
    const kept = page.waitForResponse((r) => r.url().endsWith('/auth/me/welcome') && r.ok());
    await started(page).getByRole('button', { name: 'Hide this' }).click();
    await expect(started(page)).toHaveCount(0);
    await kept;
    await page.reload();
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
    await expect(started(page)).toHaveCount(0);
  });
});

test('help while writing a message: the text stays, and so does the window', async ({ page, account }) => {
  await account.useProfile();
  await account.post('/templates/starters', {});
  const { id } = await account.post('/companies', { name: 'Test Company', source: 7, email: 'a@testcompany.example' });
  await page.goto(`/companies/${id}`);
  await page.getByRole('main').getByRole('button', { name: 'Write message' }).click();
  const message = page.getByRole('dialog', { name: 'Write message' });
  await message.getByLabel('Template').selectOption('First email');
  await message.getByLabel('Message', { exact: true }).fill('My own words, not saved yet');
  await message.getByRole('button', { name: 'Help with this window' }).click();
  for (const heading of ['What this is for', 'What you can do here', 'Example']) await expect(panel(page).getByRole('heading', { name: heading })).toBeVisible();

  // From topic to topic, and back.
  await panel(page).getByRole('button', { name: 'All help topics' }).click();
  await panel(page).getByRole('button', { name: 'Deals', exact: true }).click();
  await expect(panel(page).getByRole('heading', { name: 'Deals', exact: true })).toBeVisible();
  await panel(page).getByRole('button', { name: 'Back' }).click();
  await expect(panel(page)).toContainText('All help topics');
  // Escape closes the help only.
  await page.keyboard.press('Escape');
  await expect(panel(page)).toHaveCount(0);
  await expect(message.getByLabel('Message', { exact: true })).toHaveValue('My own words, not saved yet');
  await expect(page.getByRole('dialog', { name: 'Close without saving?' })).toHaveCount(0);

  // The small "?" inside the window, the same.
  await message.getByRole('button', { name: 'Explain: What is added under your message' }).click();
  await expect(message.getByRole('note')).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(message.getByRole('note')).toHaveCount(0);
  await expect(message.getByLabel('Message', { exact: true })).toHaveValue('My own words, not saved yet');
});

test('Help: search, a topic, a link from it, and the numbers from the settings', async ({ page, account }) => {
  await page.goto('/help');
  const topics = page.getByRole('main').getByRole('listitem');
  await expect(topics).toHaveCount(14);
  await page.getByRole('searchbox').fill('excel');
  await expect(topics.first()).toContainText('Importing from Excel');
  await page.getByRole('searchbox').fill('zebra');
  await expect(page.getByRole('main')).toContainText('Nothing found for “zebra”');
  await page.getByRole('button', { name: 'Show all topics' }).click();
  await page.getByRole('searchbox').fill('follow-up reply');
  await topics.filter({ hasText: 'Replies and follow-ups' }).getByRole('link').click();
  await expect(page).toHaveURL('/help/replies');
  await expect(page.getByRole('heading', { level: 1, name: 'Replies and follow-ups' })).toBeVisible();
  await expect(page.getByRole('main')).toContainText('After 7 days without an answer');

  const settings = await account.get<object>('/account/settings');
  await account.put('/account/settings', { ...settings, followUpCadenceDays: 1 });
  await page.reload();
  await expect(page.getByRole('main')).toContainText('After 1 day without an answer');
  await page.getByRole('main').getByRole('link', { name: 'Settings' }).click();
  await expect(page).toHaveURL('/settings');
  await page.goto('/help/nothing-like-this');
  await expect(page.getByRole('heading', { name: 'There is no such help topic' })).toBeVisible();
});

const MARKS = 'bd-help-button button, bd-hint button';

/** With Tab alone to every "?" of what is in front, Enter to open it, Escape to close it, and the focus is where it was. */
async function byKeyboard(page: Page): Promise<string[]> {
  const inFront = (await page.locator('dialog[open]').count()) ? page.locator('dialog[open]').last() : page.locator('body');
  const all = inFront.locator(MARKS).filter({ visible: true });
  await expect(all.first()).toBeVisible();
  const expected = await all.count();
  await all.evaluateAll((buttons) => buttons.forEach((b, i) => b.setAttribute('data-mark', String(i))));
  const seen = new Set<string>();
  const problems: string[] = [];
  if (!(await page.locator('dialog[open]').count())) await page.evaluate(() => (document.activeElement as HTMLElement)?.blur());
  const current = () => page.evaluate(() => ({ mark: document.activeElement?.getAttribute('data-mark') ?? null, name: document.activeElement?.textContent?.trim() ?? '' }));
  for (let i = 0; i < 200 && seen.size < expected; i++) {
    await page.keyboard.press('Tab');
    const { mark, name } = await current();
    if (mark === null || seen.has(mark)) continue;
    seen.add(mark);
    const shown = name.startsWith('Explain') ? inFront.getByRole('note') : panel(page).getByRole('heading', { name: 'What this is for' });
    await page.keyboard.press('Enter');
    await expect(shown, name).toBeVisible();
    await page.keyboard.press('Escape');
    await expect(shown, name).toHaveCount(0);
    if ((await current()).mark !== mark) problems.push(`the focus was lost after ${name}`);
  }
  if (seen.size < expected) problems.push(`only ${seen.size} of ${expected} reached`);
  return problems;
}

const KEYBOARD = [
  ['today', 'companies', 'people'], ['company', 'person', 'deals'], ['deal', 'activity', 'settings'], ['log-panel', 'capture-box', 'template-form'], ['company-form', 'person-form', 'deal-form'],
];
for (const names of KEYBOARD) test(`every "?" by keyboard: ${names.join(', ')}`, async ({ page, account }) => {
  test.setTimeout(90_000);
  const list = screens(await fill(account)).filter((s) => names.includes(s.name));
  expect(list).toHaveLength(names.length);
  for (const screen of list) {
    await show(page, screen);
    expect(await byKeyboard(page), screen.name).toEqual([]);
  }
});

test('every "?" by keyboard: writing an email', async ({ page, account }) => {
  test.setTimeout(90_000);
  const list = emailScreens(account);
  for (const screen of [list[0], list.find((s) => s.name === 'email-compose')!]) await show(page, screen);
  expect(await byKeyboard(page)).toEqual([]);
});
