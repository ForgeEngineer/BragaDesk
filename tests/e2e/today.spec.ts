import { Page } from '@playwright/test';
import { Account, card, dayLabel, expect, isoDay, row, test } from './fixtures';

const GREETING = /^Good (morning|afternoon|evening), Pat$/;
const CALL = 1;
const EMAIL = 2;
const OUT = 1;
const IN = 2;
const ago = (days: number): string => new Date(Date.now() - days * 86_400_000).toISOString();

const first = (page: Page) => card(page, 'Do this first');
const then = (page: Page) => card(page, 'Then');
const fresh = (page: Page) => card(page, 'New people to contact');
/** Every item, by the button all of them have. */
const names = (page: Page): Promise<string[]> =>
  page.getByRole('main').getByRole('button', { name: /^(Snooze|Try later): / }).evaluateAll((all) => all.map((b) => b.getAttribute('aria-label')!.replace(/^[^:]+: /, '')));
const menuNumber = (page: Page) => page.getByRole('navigation').getByRole('link', { name: /^Today/ }).filter({ visible: true });

const add = async (account: Account, name: string, more: object = {}): Promise<string> =>
  (await account.post('/companies', { name, source: 7, phone: '704-555-0100', email: 'office@acme.example', ...more })).id;
const log = (account: Account, companyId: string, direction: number, days: number, type = CALL): Promise<unknown> =>
  account.post('/activities', { type, direction, summary: 'About the job', companyId, occurredUtc: ago(days) });

test('a reply, an expiring quote, an overdue task: in that order, with the reply first', async ({ page, account }) => {
  const late = await add(account, 'Acme Fencing');
  const quote = await add(account, 'Birch Roofing');
  const reply = await add(account, 'Cobalt Tile');
  await account.post('/tasks', { title: 'Send photos', dueOn: isoDay(-2), companyId: late });
  const deal = await account.post('/deals', { title: 'New roof', companyId: quote, value: 9200, expiresOn: isoDay(0) });
  await account.post('/tasks', { title: 'Look at the roof', dueOn: isoDay(0), dealId: deal.id });
  await log(account, reply, OUT, 3, EMAIL);
  await log(account, reply, IN, 1, EMAIL);
  await account.post('/tasks', { title: 'Renew license', dueOn: isoDay(0) });

  await page.goto('/');
  await expect(page.getByRole('heading', { level: 1 })).toHaveText(GREETING);
  await expect(page.getByText('4 things need you today · $9,200 is waiting on them. Start with Cobalt Tile: they replied yesterday.')).toBeVisible();
  await expect(first(page)).toContainText('Cobalt Tile');
  await expect(first(page).locator('.bd-btn--main')).toHaveText(/Email/); // the way they answered
  await expect(first(page).locator('.bd-btn--main')).toHaveCount(1);
  expect(await names(page)).toEqual(['Cobalt Tile', 'Birch Roofing', 'Acme Fencing', 'Renew license']);
  const quoted = then(page).getByRole('listitem').filter({ has: page.getByRole('link', { name: 'Birch Roofing', exact: true }) }).first();
  await expect(quoted).toContainText('The quote for “New roof” expires today');
  await expect(quoted.getByRole('list', { name: 'Also' })).toContainText('“Look at the roof” is due today');
  await expect(then(page)).toContainText('“Send photos” was due 2 days ago');
  await expect(menuNumber(page)).toContainText('4');
  await expect(page.getByText('This week:')).toContainText('$9,200 open · 0 won');

  // Finish the overdue task, and take it back.
  await page.getByRole('button', { name: 'Done: “Send photos” was due 2 days ago' }).click();
  await expect(page.getByRole('link', { name: 'Acme Fencing' })).toHaveCount(0);
  await expect(menuNumber(page)).toContainText('3');
  await page.getByRole('button', { name: 'Undo' }).click();
  await expect(page.getByRole('link', { name: 'Acme Fencing', exact: true })).toBeVisible();

  // The number in the menu is there on every screen.
  await page.goto('/companies');
  await expect(menuNumber(page)).toContainText('4');
});

test('log a call from Today: the item leaves the list', async ({ page, account }) => {
  const acme = await add(account, 'Acme Fencing');
  await log(account, acme, OUT, 8);
  await page.goto('/');
  await expect(first(page)).toContainText('No reply in 8 days, 1 try so far');
  await first(page).getByRole('link', { name: 'Call Acme Fencing' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-opened', 'tel:7045550100');
  const dialog = page.getByRole('dialog', { name: 'What happened?' });
  await dialog.getByRole('button', { name: 'Called, no answer' }).click();
  await expect(dialog).toBeHidden();
  await expect(first(page)).toHaveCount(0);
  await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  await expect(fresh(page)).toContainText('Nobody new to suggest');
  await expect(menuNumber(page)).toHaveText('Today');
  await expect(page.getByText('This week:')).toContainText(/[12] touch(es)? · 0 replies/);
});

test('snooze an item, undo, snooze again; a reply brings it back', async ({ page, account }) => {
  const acme = await add(account, 'Acme Fencing');
  await log(account, acme, OUT, 8);
  await account.post('/tasks', { title: 'Send photos', dueOn: isoDay(0), companyId: acme });
  await page.goto('/');
  const snooze = async (): Promise<void> => {
    await first(page).getByRole('button', { name: 'Snooze: Acme Fencing' }).click();
    await first(page).getByRole('button', { name: 'Next week' }).click();
    await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  };
  const dueOn = async (): Promise<string> => (await account.get<{ items: { dueOn: string }[] }>('/tasks')).items[0].dueOn;
  await snooze();
  await expect.poll(dueOn).toBe(isoDay(7));
  await page.getByRole('button', { name: 'Undo' }).click();
  await expect(first(page)).toContainText('Acme Fencing');
  expect(await dueOn()).toBe(isoDay(0));

  await snooze();
  await page.reload();
  await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  await log(account, acme, IN, 0);
  await page.reload();
  await expect(first(page)).toContainText('They replied today');
});

test('a task on its own: snooze moves its day; "Try later or let it go?" lets go, with undo', async ({ page, account }) => {
  await account.post('/tasks', { title: 'Renew license', dueOn: isoDay(-1) });
  const acme = await add(account, 'Acme Fencing');
  for (const days of [30, 20, 10]) await log(account, acme, OUT, days);
  await page.goto('/');
  await expect(first(page)).toContainText('“Renew license” was due yesterday');
  await first(page).getByRole('button', { name: 'Snooze: Renew license' }).click();
  await first(page).getByRole('button', { name: 'In 3 days' }).click();
  await expect(page.getByText(`Back on ${dayLabel(3)}.`)).toBeVisible();

  await expect(first(page)).toContainText('No reply in 10 days after 3 tries. Try later or let it go?');
  await expect(first(page).getByRole('button', { name: 'Try later: Acme Fencing' })).toBeVisible();
  await first(page).getByRole('button', { name: 'Let it go: Acme Fencing' }).click();
  await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  await page.getByRole('button', { name: 'Undo' }).last().click();
  await expect(first(page)).toContainText('Acme Fencing');
  const { items } = await account.get<{ items: { dueOn: string }[] }>('/tasks');
  expect(items.map((t) => t.dueOn)).toEqual([isoDay(3)]);
});

test('ten at a time, then show more', async ({ page, account }) => {
  await Promise.all(Array.from({ length: 13 }, (_, i) => account.post('/tasks', { title: `Task ${String(i + 1).padStart(2, '0')}`, dueOn: isoDay(0) })));
  await page.goto('/');
  await expect(then(page).getByRole('listitem')).toHaveCount(9);
  await page.getByRole('button', { name: 'Show more (3 left)' }).click();
  await expect(then(page).getByRole('listitem')).toHaveCount(12);
  await expect(page.getByRole('button', { name: /^Show more/ })).toHaveCount(0);
});

test('the daily number of new people: done for today, then five more', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/');
  const people = fresh(page).getByRole('button', { name: /^Not a fit/ });
  await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  await expect(people).toHaveCount(5);
  await expect(fresh(page)).toContainText('0 of 5 today');

  const contact = async (): Promise<void> => {
    await fresh(page).getByRole('button', { name: /^What happened\?/ }).first().click();
    await page.getByRole('dialog').getByRole('button', { name: 'Call', exact: true }).click();
    await page.getByRole('dialog').getByRole('button', { name: 'Called, no answer' }).click();
    await expect(page.getByRole('dialog')).toBeHidden();
  };
  await contact();
  await expect(people).toHaveCount(4);
  await expect(fresh(page)).toContainText('1 of 5 today');
  const { newContacts } = await account.get<{ newContacts: { companies: { id: string }[] } }>('/today');
  for (const c of newContacts.companies.slice(0, 3)) await log(account, c.id, OUT, 0);
  await page.reload();
  await expect(people).toHaveCount(1);
  await contact();
  await expect(fresh(page)).toContainText('Done for today. 5 first contacts made.');
  await expect(people).toHaveCount(0);
  await fresh(page).getByRole('button', { name: 'Show 5 more' }).click();
  await expect(people).toHaveCount(5);
});

test('"Not a fit" and "Skip for now", with undo', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/');
  const button = (what: string) => fresh(page).getByRole('button', { name: new RegExp(`^${what}: `) }).first();
  const status = async (name: string): Promise<number> => (await account.get<{ items: { status: number }[] }>(`/companies?search=${encodeURIComponent(name)}`)).items[0].status;

  const name = (await button('Not a fit').getAttribute('aria-label'))!.replace('Not a fit: ', '');
  await button('Not a fit').click();
  await expect(fresh(page).getByRole('link', { name, exact: true })).toHaveCount(0);
  await expect(fresh(page).getByRole('button', { name: /^Not a fit/ })).toHaveCount(5); // the next one takes its place
  expect(await status(name)).toBe(4);
  await page.getByRole('button', { name: 'Undo' }).click();
  await expect(fresh(page).getByRole('link', { name, exact: true })).toBeVisible();
  expect(await status(name)).toBe(1);

  await button('Skip for now').click();
  await expect(fresh(page).getByRole('link', { name, exact: true })).toHaveCount(0);
  await expect(page.getByText(`${name} is skipped for now.`)).toBeVisible(); // it is hidden at once, but saved only now
  await page.reload();
  await expect(fresh(page).getByRole('button', { name: /^Not a fit/ })).toHaveCount(5);
  await expect(fresh(page).getByRole('link', { name, exact: true })).toHaveCount(0);
  expect(await status(name)).toBe(1);
});

test('focus tags and the daily number, from Settings', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/settings');
  const form = card(page, 'Account');
  await form.getByLabel('Add a focus tag').selectOption('cedar county');
  await form.getByLabel('New people a day').fill('25');
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  await page.goto('/');
  const { items } = await account.get<{ items: { name: string }[] }>('/companies?tag=cedar%20county&pageSize=50');
  await expect(fresh(page).getByRole('button', { name: /^Not a fit/ })).toHaveCount(items.length);

  await page.goto('/settings');
  await form.getByLabel('New people a day').fill('0');
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  await page.goto('/');
  await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  await expect(fresh(page)).toHaveCount(0);
});

test('"Asked not to be contacted" removes them everywhere', async ({ page, account }) => {
  const acme = await add(account, 'Acme Fencing');
  await account.post('/people', { name: 'Ana Ruiz', companyId: acme, phone: '704-555-0101', source: 7 });
  await account.post('/deals', { title: 'New fence', companyId: acme, value: 500, expiresOn: isoDay(-1) });
  await account.post('/activities/with-follow-up', { type: CALL, direction: OUT, summary: 'Called', companyId: acme, followUpOn: isoDay(0) });
  await account.post('/tasks', { title: 'Return the samples', dueOn: isoDay(0), companyId: acme });
  await page.goto('/');
  await expect(first(page)).toContainText('expired yesterday');
  await first(page).getByRole('button', { name: 'What happened? Acme Fencing' }).click();
  const dialog = page.getByRole('dialog', { name: 'What happened?' });
  await expect(dialog.getByLabel('Asked not to be contacted')).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Call', exact: true }).click();
  await dialog.getByRole('button', { name: 'They contacted me' }).click();
  await dialog.getByLabel('Asked not to be contacted').check();
  await expect(dialog.getByLabel('Remind me to follow up')).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(page.getByText('Saved to Acme Fencing. Marked Do not contact, and 1 reminder closed.')).toBeVisible();

  // Only the task I wrote myself stays, and nothing there offers to contact them.
  await expect(first(page)).toContainText('“Return the samples” is due today');
  await expect(first(page)).not.toContainText('expired');
  await expect(first(page).getByRole('link', { name: /^(Call|Email|LinkedIn)/ })).toHaveCount(0);
  await first(page).getByRole('button', { name: 'More for: Acme Fencing' }).click();
  await expect(first(page).getByRole('button', { name: 'Write message' })).toHaveCount(0);
  await first(page).getByRole('link', { name: 'Open', exact: true }).click();
  await expect(page.getByText('Do not contact.')).toBeVisible();
  await expect(page.getByRole('main').getByRole('button', { name: 'Write message' })).toHaveCount(0);
  await expect(card(page, 'Timeline')).toContainText('Asked not to be contacted');
  await page.goto('/people');
  await expect(row(page, 'Ana Ruiz')).toContainText(/do not contact/i);
});
