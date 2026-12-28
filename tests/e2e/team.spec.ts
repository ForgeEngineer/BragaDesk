import { Page } from '@playwright/test';
import { Account, card, expect, isoDay, row, test } from './fixtures';

// Two users in one account: Sam, and Ana at her own computer.
const question = (page: Page, name: string | RegExp) => page.getByRole('dialog', { name });
const panel = (page: Page) => page.getByRole('dialog', { name: 'Write message' });
const whose = (page: Page) => page.getByRole('group', { name: 'Whose list' });
// By role: the text of a label around a list has the choices in it too.
const choice = (page: Page, name: string) => page.getByRole('main').getByRole('combobox', { name, exact: true });
const opened = (page: Page) => page.evaluate(() => document.documentElement.dataset['opened'] ?? null);

async function odette(account: Account): Promise<{ company: string; person: string }> {
  const company = await account.post('/companies', { name: 'Acme & Sons', phone: '704-555-0170', source: 7 });
  const person = await account.post('/people', { name: 'Odette Díaz', companyId: company.id, email: 'odette@acme.example', source: 7 });
  await account.put(`/companies/${company.id}/primary-contact`, { personId: person.id });
  await account.post('/templates/starters', {});
  return { company: company.id, person: person.id };
}

test('Ana calls, Sam sees who it was and is asked before writing; a task Sam gives to Ana is on her Today, not on his', async ({ page, account, ana }) => {
  const { company } = await odette(account);

  // Ana calls: nobody contacted them before, so nothing is asked, and she is in charge from then on.
  await ana.page.goto(`/companies/${company}`);
  await expect(choice(ana.page, 'In charge')).toHaveValue('');
  await ana.page.getByRole('main').getByRole('link', { name: /^Call Acme/ }).first().click();
  await ana.page.getByRole('dialog').getByRole('button', { name: 'Called, no answer' }).click();
  await expect(card(ana.page, 'Timeline')).toContainText('You called');
  await expect(choice(ana.page, 'In charge').locator('option:checked')).toHaveText('You');

  // Sam sees it.
  await page.goto('/companies');
  await expect(row(page, 'Acme & Sons')).toContainText('In charge: Ana');
  await row(page, 'Acme & Sons').getByRole('link', { name: 'Acme & Sons', exact: true }).click();
  await expect(card(page, 'Timeline')).toContainText('Ana called');

  // Asked once, before writing. A no opens nothing.
  await page.getByRole('main').getByRole('button', { name: 'Write message' }).click();
  await expect(question(page, 'Ana is in charge of Acme & Sons, and called them today.')).toContainText('Contact them anyway?');
  await question(page, /^Ana is in charge/).getByRole('button', { name: 'Cancel' }).click();
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await page.getByRole('main').getByRole('button', { name: 'Write message' }).click();
  await question(page, /^Ana is in charge/).getByRole('button', { name: 'Contact them anyway' }).click();
  await expect(panel(page)).toBeVisible();
  await page.keyboard.press('Escape');

  // Calling asks the same, and follows the link only after a yes.
  const call = page.getByRole('main').getByRole('link', { name: /^Call Acme/ }).first();
  await call.click();
  await question(page, /^Ana is in charge/).getByRole('button', { name: 'Cancel' }).click();
  expect(await opened(page)).toBeNull();
  await call.click();
  await question(page, /^Ana is in charge/).getByRole('button', { name: 'Contact them anyway' }).click();
  await expect(page.getByRole('dialog', { name: 'What happened?' })).toBeVisible();
  expect(await opened(page)).toBe('tel:7045550170');
  await page.keyboard.press('Escape');

  // Sam gives a task to Ana.
  await page.goto('/');
  await page.getByRole('button', { name: 'Add a task' }).click();
  const form = page.getByRole('dialog', { name: 'Add a task' });
  await form.getByLabel(/^What to do/).fill('Order the new sign');
  await form.getByLabel('Who does it').selectOption('Ana');
  await form.getByRole('button', { name: 'Save task' }).click();
  await expect(page.getByText('Task saved. Ana sees it on Today.')).toBeVisible();
  await expect(whose(page).getByRole('button', { name: 'Mine', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('main')).not.toContainText('Order the new sign');
  await whose(page).getByRole('button', { name: 'Everybody', exact: true }).click();
  await expect(page.getByRole('main')).toContainText('“Order the new sign” is due today, for Ana');
  await page.reload();
  await expect(whose(page).getByRole('button', { name: 'Everybody', exact: true })).toHaveAttribute('aria-pressed', 'true');

  await ana.page.goto('/');
  await expect(whose(ana.page).getByRole('button', { name: 'Mine', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(ana.page.getByRole('main')).toContainText('Order the new sign');
});

test('Send asks again when a teammate did something in the meantime, and never twice about the same', async ({ page, account, ana, watch }) => {
  watch.expect(409, /\/api\/v1\/emails$/);
  const { company, person } = await odette(account);
  await account.useMailbox();
  await page.goto(`/companies/${company}`);
  await page.getByRole('main').getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  await panel(page).getByLabel('Message', { exact: true }).fill('Hi Odette, one question.');
  await ana.account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: company, personId: person });

  await panel(page).getByRole('button', { name: 'Send', exact: true }).click();
  await expect(question(page, /Ana .*called Odette today/)).toBeVisible();
  await question(page, /called Odette/).getByRole('button', { name: 'Contact them anyway' }).click();
  await expect(panel(page)).toHaveCount(0);
  await expect(card(page, 'Timeline')).toContainText('You emailed Odette Díaz');

  // One question for both reasons when it opens, so Send has nothing left to ask.
  await page.getByRole('main').getByRole('button', { name: 'Write message' }).click();
  await expect(question(page, /You emailed Odette today\..*Ana .*called Odette today/)).toBeVisible();
  await question(page, /called Odette/).getByRole('button', { name: 'Contact them anyway' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  await panel(page).getByLabel('Message', { exact: true }).fill('Hi Odette, one more thing.');
  await panel(page).getByRole('button', { name: 'Send', exact: true }).click();
  await expect(panel(page)).toHaveCount(0);
  await expect(card(page, 'Timeline').getByText('You emailed Odette Díaz')).toHaveCount(2);
});

test('who is in charge: change it, filter by it, and see it on deals', async ({ page, account, ana }) => {
  void ana;
  const { company } = await odette(account);
  await account.post('/companies', { name: 'Harbor Light Bakery', source: 7 });
  await account.post('/deals', { title: 'New sign', companyId: company, value: 900 });
  await page.goto(`/companies/${company}`);
  await choice(page, 'In charge').selectOption('You');
  await expect(choice(page, 'In charge').locator('option:checked')).toHaveText('You');

  await page.goto('/companies');
  const filter = choice(page, 'In charge');
  await filter.selectOption('Mine');
  await expect(row(page, 'Harbor Light Bakery')).toHaveCount(0);
  await expect(row(page, 'Acme & Sons')).toContainText('In charge: you');
  await filter.selectOption("Nobody's");
  await expect(row(page, 'Acme & Sons')).toHaveCount(0);
  await expect(row(page, 'Harbor Light Bakery')).toContainText('Nobody in charge');
  await filter.selectOption('Ana');
  await expect(page.getByText('No companies match.')).toBeVisible();
  await page.getByRole('button', { name: 'Clear the filters' }).click();
  await expect(row(page, 'Acme & Sons')).toBeVisible();

  await page.goto('/people?inCharge=me');
  await expect(row(page, 'Odette Díaz')).toContainText('In charge: you');
  await page.goto('/deals');
  await expect(page.locator('bd-deal-card')).toContainText('In charge: you');
  await filter.selectOption('Ana');
  await expect(page.locator('bd-deal-card')).toHaveCount(0);
});

test('Activity shows who, and only one of them when asked; tasks change hands', async ({ page, account, ana }) => {
  const { company } = await odette(account);
  await account.post('/activities', { type: 4, direction: 3, summary: 'Closed on Mondays', companyId: company });
  await ana.account.post('/activities', { type: 1, direction: 2, summary: 'Asked for a price', companyId: company });
  await account.post('/tasks', { title: 'Send photos', dueOn: isoDay(0), companyId: company });
  await page.goto('/activity');
  await expect(page.getByRole('main')).toContainText('You wrote a note');
  await expect(page.getByRole('main')).toContainText('They called Ana');
  await choice(page, 'Who').selectOption('Ana');
  await expect(page.getByRole('main')).not.toContainText('You wrote a note');
  await expect(page.getByRole('main')).toContainText('They called Ana');

  await page.goto(`/companies/${company}`);
  await expect(card(page, 'Tasks')).toContainText('You do this');
  await page.getByRole('button', { name: 'More for: Send photos' }).click();
  await page.getByRole('button', { name: 'Change name, date or who does it' }).click();
  await page.getByRole('dialog').getByLabel('Who does it').selectOption('Ana');
  await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
  await expect(card(page, 'Tasks')).toContainText('Ana does this, from you');
  await ana.page.goto(`/companies/${company}`);
  await expect(card(ana.page, 'Tasks')).toContainText('You do this, from Sam');
  await card(ana.page, 'Tasks').getByRole('button', { name: 'Done: Send photos' }).click();
  await card(ana.page, 'Tasks').getByText('Done (1)').click();
  await expect(card(ana.page, 'Tasks')).toContainText('Done by you');
});

test('a text that names Ana gives her nothing until Sam chooses', async ({ page, account, ana }) => {
  await odette(account);
  await account.useAi();
  await page.goto('/');
  await page.getByRole('textbox', { name: 'What happened?' }).fill('Talked to Odette, Ana will send the quote by Friday');
  await page.getByRole('main').getByRole('button', { name: 'Continue' }).click();
  const review = page.getByRole('dialog', { name: 'Is this right?' });
  await expect(review.getByLabel('Who does it')).toHaveValue('');
  await expect(review.getByLabel('Who is in charge of them')).toHaveValue('keep');
  await review.getByRole('button', { name: 'Looks right' }).click();
  await expect(review.getByRole('alert')).toContainText('Choose who does this.');
  await review.getByLabel('Who does it').selectOption('Ana');
  await review.getByRole('button', { name: 'Looks right' }).click();
  await expect(review).toHaveCount(0);
  const { items } = await ana.account.get<{ items: { assignedToUserId: string }[] }>('/tasks?done=false');
  expect(items.map((t) => t.assignedToUserId)).toContain(ana.account.userId);
});

test('a reply to Ana: she can read it; Sam sees that it came, never what it says', async ({ page, account, ana }) => {
  const { company, person } = await odette(account);
  await account.useProfile();
  await ana.account.useOwnMailbox();
  const secret = 'The blue one, please';
  await ana.account.post('/emails', {
    key: crypto.randomUUID(), companyId: company, personId: person, to: 'odette@acme.example', subject: 'Which color?', body: `Hi Odette. [mail reply: ${secret}]`,
    includeFooter: true, followUp: false, evenIfRecent: true,
  });
  await ana.account.post('/mailbox/check', {});
  await ana.page.goto('/');
  await expect(ana.page.getByRole('main')).toContainText(secret);
  await account.put('/today/view', { everybody: true });
  await page.goto('/');
  await expect(page.getByRole('main')).toContainText(/Odette.* replied to Ana/);
  await expect(page.locator('body')).not.toContainText(secret);
  await page.goto(`/companies/${company}`);
  await expect(card(page, 'Timeline')).toContainText('Odette Díaz emailed Ana');
  await expect(page.locator('body')).not.toContainText(secret);
  // Only the email Ana sent, as before: what we sent is on the shared timeline, what they answered is hers.
  await expect(card(page, 'Timeline').getByRole('button', { name: 'Show message' })).toHaveCount(1);
});

test('with one user no screen names anybody, filters by anybody or asks', async ({ page, account }) => {
  const { company } = await odette(account);
  await account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: company });
  await account.post('/tasks', { title: 'Send photos', dueOn: isoDay(0), companyId: company });
  await account.post('/deals', { title: 'New sign', companyId: company });
  let asked = 0;
  page.on('request', (r) => { if (r.url().includes('contact-check')) asked++; });
  const [companies, people, deals] = ['/companies', '/people', '/deals'];
  for (const [url, ready] of [['/', 'Send photos'], [companies, 'Acme & Sons'], [people, 'Odette Díaz'], [deals, 'New sign'], ['/activity', 'Call from you'], [`/companies/${company}`, 'Call from you']]) {
    await page.goto(url);
    await expect(page.getByRole('main')).toContainText(ready);
    await expect(page.getByRole('main')).not.toContainText(/in charge|You called|You do this|Everybody|Mine/);
    await expect(page.locator('bd-in-charge-filter select, [aria-label="Whose list"], [name="by"], [name="inCharge"], [name="whoDoes"]')).toHaveCount(0);
  }
  await page.getByRole('main').getByRole('button', { name: 'Write message' }).click();
  await expect(panel(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: 'Help with this page' }).click();
  await expect(page.getByRole('heading', { name: 'What this is for' })).toBeVisible();
  await expect(page.getByRole('dialog')).not.toContainText(/teammate|in charge/i);
  expect(asked).toBe(0);
});

test('the Team page: each sees what the other did, in words anybody understands, and nothing that is private', async ({ page, account, ana }) => {
  const { company, person } = await odette(account);
  await account.post('/activities', { type: 4, direction: 3, summary: 'SecretNote', companyId: company });
  await account.post('/tasks', { title: 'Order the new sign', dueOn: isoDay(-1), companyId: company, assignedToUserId: ana.account.userId });
  await account.post('/tasks', { title: 'Send the photos', dueOn: isoDay(1), assignedToUserId: ana.account.userId });
  await account.useProfile();
  await ana.account.useOwnMailbox();
  await ana.account.post('/emails', {
    key: crypto.randomUUID(), companyId: company, personId: person, to: 'odette@acme.example', subject: 'Earlier', body: '[mail reply: SecretWordsOfTheReply]',
    includeFooter: false, followUp: false, evenIfRecent: true, seenContact: null,
  });
  await ana.account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: company });
  await ana.account.send('POST', '/mailbox/check');

  const cardOf = (p: Page, name: string) => card(p, 'What the team is doing').getByRole('listitem').filter({ has: p.getByRole('heading', { name }) });
  for (const [p, first, second] of [[page, 'Sam (you)', 'Ana'], [ana.page, 'Ana (you)', 'Sam']] as const) {
    await p.goto('/');
    await p.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Team' }).click();
    await expect(p).toHaveURL('/team');
    await expect(card(p, 'What the team is doing').getByRole('heading', { level: 3 })).toHaveText([first, second]);
    const hers = cardOf(p, first.startsWith('Ana') ? first : 'Ana');
    await expect(hers.locator('dl')).toHaveText(/1\s*Calls\s*1\s*Emails\s*0\s*Meetings\s*0\s*Notes/);
    await expect(hers).toContainText(/Last: (Ana|You) called Acme & Sons, (just now|\d+ minutes? ago)/);
    await expect(hers).toContainText('In charge of 1 customer');
    await expect(hers.getByRole('link', { name: '2 open tasks, 1 overdue: Ana' })).toBeVisible();
    const his = cardOf(p, first.startsWith('Sam') ? first : 'Sam');
    await expect(his).toContainText(/(Sam|You) wrote a note about Acme & Sons/);
    await expect(his).toContainText('No open tasks');
    await expect(card(p, 'Latest from the team').getByRole('listitem')).toHaveCount(4);
    await expect(card(p, 'Latest from the team')).toContainText(/Acme & Sons emailed (Ana|you), /);
    await expect(p.locator('body')).not.toContainText(/Secret|last seen|online|%/i);
  }

  // A member has no button of a manager.
  await expect(ana.page.getByText('Only a manager can invite people')).toBeVisible();
  await expect(ana.page.getByRole('main').getByRole('button', { name: /Invite|Change|New link|Cancel|Remove|Bring/ })).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Invite somebody' })).toBeVisible();

  await cardOf(page, 'Ana').getByRole('link', { name: 'See everything: Ana' }).click();
  await expect(choice(page, 'Who').locator('option:checked')).toHaveText('Ana');
  await expect(page.getByRole('main')).toContainText('Ana called');
  await expect(page.getByRole('main')).not.toContainText('You wrote a note');
  await page.goBack();
  await cardOf(page, 'Ana').getByRole('link', { name: /^2 open tasks/ }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Open tasks of Ana' })).toBeVisible();
  await expect(card(page, 'Open tasks').getByRole('listitem')).toContainText(['Order the new sign', 'Send the photos']);
  await page.getByRole('button', { name: 'Done: Order the new sign' }).click();
  await expect(card(page, 'Open tasks').getByRole('listitem')).toHaveCount(1);
  await page.getByRole('main').getByRole('link', { name: 'Team', exact: true }).click();
  await expect(cardOf(page, 'Ana').getByRole('link', { name: '1 open task: Ana' })).toBeVisible();

  // The address it had before still works, and so does a reload.
  await page.goto('/settings/team');
  await expect(page).toHaveURL('/team');
  await page.reload();
  await expect(card(page, 'Latest from the team')).toBeVisible();
});

test('alone, the Team page shows my own card and what a team would see', async ({ page, account }) => {
  const company = (await account.post('/companies', { name: 'Acme & Sons', source: 7 })).id;
  await account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: company });
  await page.goto('/settings');
  await page.getByRole('link', { name: 'Open Team' }).click();
  await expect(card(page, 'What you are doing').getByRole('heading', { level: 3 })).toHaveText(['Pat Owner (you)']);
  await expect(card(page, 'What you are doing')).toContainText('You called Acme & Sons');
  await expect(page.getByText('When somebody joins, you see here what each of you did')).toBeVisible();
  await expect(card(page, 'Latest from the team')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Invite somebody' })).toHaveCount(1);
  await expect(page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Team' })).toHaveAttribute('aria-current', 'page');
});
