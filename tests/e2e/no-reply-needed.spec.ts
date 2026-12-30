import { Page } from '@playwright/test';
import { Account, card, expect, isoDay, test } from './fixtures';

// "No reply needed": they wrote or called, and no written answer is needed. The mailbox is made up (Dev__FakeMail).
const CALL = 1;
const OUT = 1;
const IN = 2;
const ago = (days: number): string => new Date(Date.now() - days * 86_400_000).toISOString();

const first = (page: Page) => card(page, 'Do this first');
const then = (page: Page) => card(page, 'Then');
const notice = (page: Page) => page.locator('bd-toasts');
const taskForm = (page: Page) => page.getByRole('dialog', { name: 'Add a task' });
const message = (page: Page) => page.getByRole('dialog', { name: /^Message from/ });
const menuNumber = (page: Page) => page.getByRole('navigation').getByRole('link', { name: /^Today/ }).filter({ visible: true });
const noReply = (page: Page, name: string) => page.getByRole('main').getByRole('button', { name: `No reply needed: ${name}` });
const caughtUp = (page: Page) => page.getByRole('heading', { name: "You're all caught up" });

const add = async (account: Account, name: string): Promise<string> => (await account.post('/companies', { name, source: 7, phone: '704-555-0100' })).id;
const log = (account: Account, companyId: string, direction: number, days: number, more: object = {}): Promise<unknown> =>
  account.post('/activities', { type: CALL, direction, summary: 'About the job', companyId, occurredUtc: ago(days), ...more });

/** Cobblewick, where Odette answered our email from her own address. */
async function odetteReplies(account: Account, words = 'Thanks, all clear.'): Promise<string> {
  const company = await add(account, 'Cobblewick');
  const person = (await account.post('/people', { name: 'Odette Díaz', companyId: company, email: 'odette@cobblewick.example', source: 7 })).id;
  await account.useMailbox();
  await account.post('/emails', {
    key: crypto.randomUUID(), companyId: company, personId: person, to: 'odette@cobblewick.example', subject: 'Your bench',
    body: `Hi Odette. [mail reply: ${words}]`, includeFooter: true, followUp: true, evenIfRecent: true,
  });
  await account.post('/mailbox/check', {});
  return company;
}

test('from "Do this first": it leaves the list, the history says so, and Undo brings it back', async ({ page, account }) => {
  const company = await odetteReplies(account);
  await page.goto('/');
  await expect(first(page)).toContainText('Odette Díaz replied');
  await expect(first(page).locator('.bd-btn--main')).toHaveText(/Reply/); // still the one that stands out
  await expect(menuNumber(page)).toContainText('1');
  const week = await page.getByText('This week:').innerText();

  await noReply(page, 'Cobblewick').click();
  await expect(caughtUp(page)).toBeVisible();
  await expect(notice(page)).toContainText('Cobblewick: no reply needed.');
  await expect(menuNumber(page)).toHaveText('Today');
  await expect(page.getByText('This week:')).toHaveText(week); // no contact, no touch

  await notice(page).getByRole('button', { name: 'Undo' }).click();
  await expect(first(page)).toContainText('Odette Díaz replied');
  await expect(menuNumber(page)).toContainText('1');

  await noReply(page, 'Cobblewick').click();
  await expect(notice(page)).toContainText('no reply needed.');
  await page.reload();
  await expect(caughtUp(page)).toBeVisible();
  await page.goto(`/companies/${company}`);
  const answer = card(page, 'Timeline').getByRole('listitem').filter({ hasText: 'Replied by email' });
  await expect(answer.getByText('No reply needed', { exact: true })).toBeVisible();
  await expect(answer.getByRole('button', { name: 'Show message' })).toBeVisible();
  await expect(card(page, 'Timeline').getByText('No reply needed')).toHaveCount(1); // not under our own email
});

test('from the list: a task of theirs stays, and "Add a task" knows who it is about', async ({ page, account }) => {
  const cobalt = await add(account, 'Cobalt Tile');
  await log(account, cobalt, IN, 2);
  const birch = await add(account, 'Birch Roofing');
  const mike = (await account.post('/people', { name: 'Mike Stone', companyId: birch, source: 7 })).id;
  await log(account, birch, OUT, 9);
  // Before the call is written down: a task planned after it would count as an answer.
  await account.post('/tasks', { title: 'Look at the roof', dueOn: isoDay(0), companyId: birch });
  await log(account, birch, IN, 1, { personId: mike });
  await page.goto('/');
  await expect(first(page)).toContainText('Cobalt Tile');
  await expect(then(page)).toContainText('Mike Stone replied yesterday');

  await then(page).getByRole('button', { name: 'No reply needed: Birch Roofing' }).click();
  await expect(then(page)).toContainText('“Look at the roof” is due today');
  await expect(then(page)).not.toContainText('replied');
  await expect(then(page)).not.toContainText('No reply in');
  await expect(noReply(page, 'Birch Roofing')).toHaveCount(0);
  await expect(menuNumber(page)).toContainText('2');

  await notice(page).getByRole('button', { name: 'Add a task' }).click();
  await expect(taskForm(page).getByRole('button', { name: 'Remove Birch Roofing' })).toBeVisible();
  await expect(taskForm(page).getByRole('button', { name: 'Remove Mike Stone' })).toBeVisible();
  await taskForm(page).getByLabel(/^What to do/).fill('Call Mike about the gutters');
  await taskForm(page).getByRole('button', { name: 'Save task' }).click();
  await expect(taskForm(page)).toBeHidden();
  const { items } = await account.get<{ items: { title: string; companyId: string; personId: string }[] }>('/tasks');
  expect(items.find((t) => t.title.startsWith('Call Mike'))).toMatchObject({ companyId: birch, personId: mike });

  // They call again: back on the list.
  await log(account, birch, IN, 0);
  await page.reload();
  await expect(page.getByRole('main')).toContainText('They replied today');
});

test('from the window with the message: Undo, then "Add a task"', async ({ page, account }) => {
  await odetteReplies(account);
  await page.goto('/');
  await first(page).getByRole('button', { name: 'Read the message: Cobblewick' }).click();
  await expect(message(page)).toContainText('Thanks, all clear.');
  const button = message(page).getByRole('button', { name: 'No reply needed', exact: true });
  await button.click();
  await expect(message(page).getByText('No reply needed. This message is off Today.')).toBeFocused();
  await expect(button).toHaveCount(0);
  await expect(menuNumber(page)).toHaveText('Today');

  await message(page).getByRole('button', { name: 'Undo' }).click();
  await expect(button).toBeFocused();
  await expect(menuNumber(page)).toContainText('1');

  await button.click();
  await message(page).getByRole('button', { name: 'Add a task' }).click();
  await expect(message(page)).toHaveCount(0);
  await expect(taskForm(page).getByRole('button', { name: 'Remove Cobblewick' })).toBeVisible();
  await expect(taskForm(page).getByRole('button', { name: 'Remove Odette Díaz' })).toBeVisible();
  await taskForm(page).getByRole('button', { name: 'Cancel' }).click();

  // Opened again from the history, it no longer waits.
  await page.goto('/activity');
  await page.getByRole('main').getByRole('button', { name: 'Show message' }).first().click();
  await expect(message(page).getByRole('button', { name: 'Reply', exact: true })).toBeEnabled();
  await expect(button).toHaveCount(0);
});

test('"Got it" is only about having seen it: the message still waits on Today', async ({ page, account }) => {
  await odetteReplies(account);
  await page.goto('/activity');
  const news = page.getByRole('region', { name: 'New messages' });
  await news.getByRole('button', { name: /^Got it/ }).click();
  await expect(news).toHaveCount(0);
  await expect(page.getByRole('main').getByText('No reply needed')).toHaveCount(0);
  await page.goto('/');
  await expect(first(page)).toContainText('Odette Díaz replied');
});

test('only with the keyboard: the focus goes to the next one, and comes back with Undo @desktop', async ({ page, account }) => {
  for (const [name, days] of [['Acme Fencing', 3], ['Birch Roofing', 2], ['Cobalt Tile', 1]] as const) await log(account, await add(account, name), IN, days);
  const item = (name: string) => page.getByRole('main').getByRole('group', { name, exact: true });
  await page.goto('/');
  await expect(first(page)).toContainText('Acme Fencing');

  await noReply(page, 'Acme Fencing').focus();
  await page.keyboard.press('Enter');
  await expect(item('Birch Roofing')).toBeFocused();
  await expect(notice(page).getByRole('status')).toContainText('Acme Fencing: no reply needed.');
  await notice(page).getByRole('button', { name: 'Undo' }).focus();
  await page.keyboard.press('Enter');
  await expect(item('Acme Fencing')).toBeFocused();

  // The last of the list: the one before it.
  await noReply(page, 'Cobalt Tile').focus();
  await page.keyboard.press('Space');
  await expect(item('Birch Roofing')).toBeFocused();
});

test('a message that came while the page was open still shows; a second window changes nothing', async ({ page, account }) => {
  const acme = await add(account, 'Acme Fencing');
  await log(account, acme, IN, 1);
  const other = await page.context().newPage();
  await other.goto('/');
  await page.goto('/');
  await expect(first(page)).toContainText('They contacted you yesterday');
  await expect(first(other)).toContainText('They contacted you yesterday');
  await log(account, acme, IN, 0);

  await noReply(page, 'Acme Fencing').click();
  await expect(first(page)).toContainText('They contacted you today');
  await noReply(other, 'Acme Fencing').click(); // its page still shows yesterday's
  await expect(first(other)).toContainText('They contacted you today');
  await noReply(other, 'Acme Fencing').click();
  await expect(caughtUp(other)).toBeVisible();
  await other.close();
});

test('a team: Ana says it, it is off everybody\'s list, and the history has her name', async ({ page, account, ana }) => {
  const acme = await add(account, 'Acme Fencing');
  await log(account, acme, IN, 1);
  await account.put(`/companies/${acme}/in-charge`, { userId: null });
  await ana.account.put('/today/view', { everybody: true });
  await ana.page.goto('/');
  await page.goto('/');
  await expect(first(page)).toContainText('Acme Fencing');
  await noReply(ana.page, 'Acme Fencing').click();
  await expect(caughtUp(ana.page)).toBeVisible();

  // Sam's page is older than that: nothing left to do, and nothing of Ana's to undo.
  await noReply(page, 'Acme Fencing').click();
  await expect(notice(page)).toContainText('Acme Fencing: this was already taken care of.');
  await expect(notice(page).getByRole('button', { name: 'Undo' })).toHaveCount(0);
  await page.goto(`/companies/${acme}`);
  await expect(card(page, 'Timeline')).toContainText('No reply needed, marked by Ana');
  await ana.page.goto(`/companies/${acme}`);
  await expect(card(ana.page, 'Timeline')).toContainText('No reply needed, marked by you');
});
