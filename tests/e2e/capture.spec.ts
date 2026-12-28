import { Page } from '@playwright/test';
import { Account, card, expect, isoDay, test } from './fixtures';

const TEXT = 'Talked to Mike, wants the roof repair, quote by Friday, budget around $4,800';
const box = (page: Page) => page.getByRole('main').getByRole('textbox', { name: 'What happened?' });
const review = (page: Page) => page.getByRole('dialog', { name: 'Is this right?' });
const normal = (page: Page) => page.getByRole('dialog', { name: 'What happened?' });
const right = (page: Page) => review(page).getByRole('button', { name: 'Looks right' }).click();

/** The next Friday; on a Friday, today. */
const friday = (): string => {
  for (let days = 0; ; days++) if (new Date(`${isoDay(days)}T00:00:00Z`).getUTCDay() === 5) return isoDay(days);
};
interface Page_<T> { items: T[]; totalCount: number }
const all = <T>(account: Account, what: string) => account.get<Page_<T>>(`/${what}?pageSize=100`).then((p) => p.items);
const nothingSaved = async (account: Account): Promise<void> => {
  for (const what of ['activities', 'tasks', 'deals']) expect(await all(account, what), what).toEqual([]);
};

async function tell(page: Page, text: string): Promise<void> {
  await box(page).fill(text);
  await page.getByRole('main').getByRole('button', { name: 'Continue' }).click();
}

async function mikeAtAcme(account: Account): Promise<{ company: string; mike: string }> {
  const company = await account.post('/companies', { name: 'Acme Roofing', source: 7 });
  const mike = await account.post('/people', { name: 'Mike Johnson', companyId: company.id, source: 7 });
  return { company: company.id, mike: mike.id };
}

test('the Mike example, from the box on Today to the saved call, task and deal', async ({ page, account }) => {
  await account.useAi();
  const { company, mike } = await mikeAtAcme(account);
  await page.goto('/');
  await tell(page, TEXT);
  const dialog = review(page);
  await expect(dialog).toContainText('Mike Johnson · Acme Roofing');
  // Everything at a glance, then the same in its fields.
  await expect(dialog).toContainText('Call, I contacted them, today');
  await expect(dialog).toContainText('Send quote, due ');
  await expect(dialog).toContainText('Roof repair, $4,800');
  await expect(dialog).toContainText(TEXT);
  await dialog.getByRole('button', { name: 'Edit what happened' }).click();
  await expect(dialog.getByLabel('Day', { exact: true })).toBeFocused();
  await dialog.getByRole('button', { name: 'Edit task: Send quote' }).click();
  await dialog.getByRole('button', { name: 'Edit deal' }).click();
  await expect(dialog.getByLabel('What it is about')).toBeFocused();
  await expect(dialog.getByLabel('Your words')).toHaveValue(TEXT);
  await expect(dialog.getByLabel('What to do')).toHaveValue('Send quote');
  await expect(dialog.getByLabel('Due', { exact: true })).toHaveValue(friday());
  await expect(dialog.getByLabel('What it is about')).toHaveValue('Roof repair');
  await expect(dialog.getByLabel('Value in dollars')).toHaveValue('4800');
  await nothingSaved(account);

  await right(page);
  await expect(page.locator('bd-toasts').getByText('Saved to Acme Roofing. Call logged, 1 task added, deal added.')).toBeVisible();
  await expect(box(page)).toHaveValue('');
  expect(await all(account, 'activities')).toMatchObject([{ type: 1, direction: 1, summary: TEXT, companyId: company, personId: mike }]);
  expect(await all(account, 'tasks')).toMatchObject([{ title: 'Send quote', dueOn: friday() }]);
  expect(await all(account, 'deals')).toMatchObject([{ title: 'Roof repair', value: 4800, companyId: company, personId: mike }]);
});

test('from their page: already chosen, one item edited, another left out', async ({ page, account }) => {
  await account.useAi();
  const { company } = await mikeAtAcme(account);
  await page.goto(`/companies/${company}`);
  await expect(page.getByRole('heading', { name: 'Acme Roofing' })).toBeVisible();
  await page.getByRole('button', { name: 'Write what happened' }).click();
  await expect(normal(page)).toContainText('With Acme Roofing');
  await normal(page).getByLabel('In your own words').fill('Called, wants the roof repair, quote by Friday, budget around $4,800');
  await normal(page).getByRole('button', { name: 'Continue' }).click();
  await expect(review(page)).toContainText('Acme Roofing');
  await review(page).getByLabel('Add a task').uncheck();
  await review(page).getByRole('button', { name: 'Edit deal' }).click();
  await review(page).getByLabel('Value in dollars').fill('5,2');
  await right(page);
  await expect(review(page).getByLabel('Value in dollars')).toBeFocused();
  await review(page).getByLabel('Value in dollars').fill('5,250');
  await right(page);
  await expect(review(page)).toHaveCount(0);
  await expect(card(page, 'Deals')).toContainText('$5,250');
  expect(await all(account, 'tasks')).toEqual([]);
});

test('two Mikes: it asks, and saves for the one I choose', async ({ page, account }) => {
  await account.useAi();
  await mikeAtAcme(account);
  const stone = await account.post('/people', { name: 'Mike Stone', source: 7 });
  await page.goto('/');
  await tell(page, TEXT);
  await expect(review(page)).toContainText('More than one contact fits. Which one?');
  await right(page);
  await expect(review(page).getByRole('alert')).toContainText('Choose who this is about.');
  await nothingSaved(account);
  await review(page).getByLabel('Mike Stone').check();
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await all(account, 'activities')).toMatchObject([{ personId: stone.id, companyId: null }]);
});

test('somebody new at a new company, with an email address', async ({ page, account }) => {
  await account.useAi();
  await page.goto('/');
  await tell(page, 'Met Dana Fields at Bluebird Movers yesterday. dana@bluebird.example');
  await expect(review(page)).toContainText('Not on your list yet');
  await expect(review(page).getByLabel('Person')).toHaveValue('Dana Fields');
  await expect(review(page).getByLabel('Company')).toHaveValue('Bluebird Movers');
  await expect(review(page)).toContainText('Meeting, yesterday');
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await all(account, 'people')).toMatchObject([{ name: 'Dana Fields', companyName: 'Bluebird Movers', email: 'dana@bluebird.example' }]);
});

test('an existing deal is changed, not added again', async ({ page, account }) => {
  await account.useAi();
  const { company } = await mikeAtAcme(account);
  const deal = await account.post('/deals', { title: 'Roof repair', companyId: company, value: 4000 });
  await page.goto('/');
  await tell(page, 'Talked to Mike, he accepted the quote');
  await expect(review(page)).toContainText('Roof repair, Won');
  await review(page).getByRole('button', { name: 'Edit deal' }).click();
  await expect(review(page).getByLabel('Which deal')).toHaveValue(deal.id);
  await right(page);
  await expect(page.getByText('deal changed (Won)')).toBeVisible();
  expect(await all(account, 'deals')).toMatchObject([{ id: deal.id, stage: 5, value: 4000 }]);
});

test('an amount nobody called the value is asked about, unticked', async ({ page, account }) => {
  await account.useAi();
  await mikeAtAcme(account);
  await page.goto('/');
  await tell(page, 'Talked to Mike, wants the roof repair, around $4,800 [ai forgets]');
  const line = review(page).getByLabel('Is $4,800 the deal value?');
  await expect(line).not.toBeChecked();
  await expect(review(page)).not.toContainText('Roof repair, $4,800');
  await line.check();
  await expect(review(page)).toContainText('Roof repair, $4,800');
  await line.uncheck();
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await all(account, 'deals')).toMatchObject([{ title: 'Roof repair', value: null }]);

  // The same without a word about a job: ticking it asks what the deal is about.
  await tell(page, 'Talked to Ann, around $5,100 [ai forgets]');
  await expect(review(page).getByLabel('Add a deal')).toHaveCount(0);
  await review(page).getByLabel('Is $5,100 the deal value?').check();
  await review(page).getByLabel('What it is about').fill('Deck');
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await all<{ title: string; value: number }>(account, 'deals')).toContainEqual(expect.objectContaining({ title: 'Deck', value: 5100 }));
});

test('another value for a deal shows old and new, and waits for a tick', async ({ page, account }) => {
  await account.useAi();
  const { company } = await mikeAtAcme(account);
  const deal = await account.post('/deals', { title: 'Roof repair', companyId: company, value: 9500 });
  const value = () => all<{ id: string; value: number }>(account, 'deals').then((d) => d.map((x) => [x.id, x.value]));
  await page.goto('/');
  await tell(page, 'Talked to Mike, budget went to $2,000');
  const line = review(page).getByLabel('Change the deal value');
  await expect(line).not.toBeChecked();
  await expect(review(page)).toContainText('$9,500 → $2,000');
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await value()).toEqual([[deal.id, 9500]]);

  await tell(page, 'Talked to Mike, budget went to $2,000');
  await line.check();
  await expect(review(page)).toContainText('Roof repair, $9,500 → $2,000');
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await value()).toEqual([[deal.id, 2000]]);
});

test('who contacted whom, and how, change with one tap', async ({ page, account }) => {
  await account.useAi();
  await mikeAtAcme(account);
  await page.goto('/');
  await tell(page, 'Talked to Mike');
  await expect(review(page)).toContainText('Call, I contacted them, today');
  await expect(review(page).getByRole('button', { name: 'I contacted them' })).toHaveAttribute('aria-pressed', 'true');
  await review(page).getByRole('button', { name: 'They contacted me' }).click();
  await expect(review(page)).toContainText('Call, they contacted me, today');
  await review(page).getByRole('button', { name: 'Email', exact: true }).click();
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await all(account, 'activities')).toMatchObject([{ type: 2, direction: 2 }]);

  // A note becomes a contact with the same tap.
  await tell(page, 'Mike has a new truck');
  await review(page).getByLabel('Someone on my list').check();
  await review(page).getByLabel('Find a person').fill('Mike');
  await review(page).getByRole('button', { name: /^Mike Johnson/ }).click();
  await expect(review(page)).toContainText('Note, today');
  await review(page).getByRole('button', { name: 'They contacted me' }).click();
  await expect(review(page)).toContainText('Call, they contacted me, today');
});

test('saving waits until their open deals are known', async ({ page, account }) => {
  await account.useAi();
  const { company } = await mikeAtAcme(account);
  await account.post('/deals', { title: 'Roof repair', companyId: company });
  let go = (): void => undefined;
  const held = new Promise<void>((resolve) => (go = resolve));
  await page.route('**/capture/deals*', async (r) => { await held; await r.continue(); });
  await page.goto('/');
  await tell(page, TEXT);
  await expect(review(page).getByRole('button', { name: 'Looks right' })).toBeDisabled();
  go();
  await expect(review(page)).toContainText('Change a deal');
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect(await all(account, 'deals')).toMatchObject([{ title: 'Roof repair', value: 4800 }]);
});

test('asked to stop: Do not contact, for the whole company unless I say otherwise', async ({ page, account }) => {
  await account.useAi();
  const { company } = await mikeAtAcme(account);
  await page.goto('/');
  await tell(page, 'Email from Mike, stop emailing');
  await expect(review(page).getByLabel('Asked not to be contacted')).toBeChecked();
  await expect(review(page).getByLabel('Nobody else at Acme Roofing either')).toBeChecked();
  await right(page);
  await expect(review(page)).toHaveCount(0);
  expect((await account.get<{ company: object }>(`/companies/${company}`)).company).toMatchObject({ doNotContact: true });
});

test('more than one customer: it says so, and my text stays', async ({ page, account }) => {
  await account.useAi();
  const text = 'Talked to Ann at Acme, then talked to Joe at Beta';
  await page.goto('/');
  await tell(page, text);
  await expect(page.getByRole('main').getByRole('alert')).toContainText('about more than one customer: Acme and Beta. Please log one at a time.');
  await expect(box(page)).toHaveValue(text);
});

for (const [why, text] of [['fails', 'Talked to Mike [ai down]'], ['answers nonsense', 'Talked to Mike [ai confused]']] as const) {
  test(`when the AI ${why}, the normal form opens with my text`, async ({ page, account, watch }) => {
    watch.expect(503, /\/capture\/propose$/);
    await account.useAi();
    const { mike } = await mikeAtAcme(account);
    await page.goto('/');
    await tell(page, text);
    const words = normal(page).getByRole('textbox', { name: 'What happened' });
    await expect(words).toHaveValue(text);
    await words.fill(`${text}, and more`);
    await page.keyboard.press('Escape');
    await expect(page.getByRole('dialog', { name: 'Close without saving?' })).toContainText('Your text stays here for next time.');
    await page.getByRole('button', { name: 'Close', exact: true }).last().click();
    await expect(normal(page)).toHaveCount(0);
    await page.reload(); // not even a reload loses it
    await expect(box(page)).toHaveValue(`${text}, and more`);

    await page.getByRole('main').getByRole('button', { name: 'Continue' }).click();
    await normal(page).getByRole('button', { name: 'Save', exact: true }).click();
    await expect(normal(page).getByRole('alert')).toContainText('Choose the person or the company');
    await normal(page).getByLabel('Person').fill('Mike');
    await normal(page).getByRole('button', { name: /^Mike Johnson/ }).click();
    await expect(normal(page)).toContainText('Acme Roofing');
    await normal(page).getByRole('button', { name: 'Call', exact: true }).click();
    await normal(page).getByLabel('Remind me to follow up').uncheck();
    await normal(page).getByRole('button', { name: 'Save', exact: true }).click();
    await expect(normal(page)).toHaveCount(0);
    expect(await all(account, 'activities')).toMatchObject([{ summary: `${text}, and more`, personId: mike }]);
    await expect(box(page)).toHaveValue('');
  });
}

test('with the AI off, no call is made and the normal form opens; signing out forgets the text', async ({ page, account }) => {
  await account.post('/companies', { name: 'Acme', source: 7 });
  let calls = 0;
  await page.route('**/capture/propose', (r) => { calls++; return r.continue(); });
  await page.goto('/');
  await expect(page.getByRole('main')).toContainText('AI is off.');
  await tell(page, 'A private word');
  await expect(normal(page)).toContainText('AI is off.');
  expect(calls).toBe(0);
  await page.keyboard.press('Escape');
  await expect(box(page)).toHaveValue('A private word');
  await page.getByRole('button', { name: 'Your account' }).click();
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  expect(await page.evaluate(() => Object.values(sessionStorage).join())).not.toContain('private');
});

test('Continue pressed before we know whether the AI is on: nothing is sent to it, and the normal form opens', async ({ page, account }) => {
  void account;
  let calls = 0;
  await page.route('**/capture/propose', (r) => { calls++; return r.continue(); });
  let answer = (): void => {};
  const wait = new Promise<void>((done) => (answer = done));
  await page.route('**/ai/status', async (r) => { await wait; await r.continue(); });
  await page.goto('/');
  await tell(page, 'Talked about shelves');
  await expect(page.getByRole('main').getByRole('button', { name: 'Reading…' })).toBeDisabled();
  answer();
  await expect(normal(page)).toContainText('AI is off.');
  await expect(normal(page).getByRole('textbox', { name: 'What happened?' }).or(normal(page).locator('textarea').first()).first()).toHaveValue('Talked about shelves');
  expect(calls).toBe(0);
});
