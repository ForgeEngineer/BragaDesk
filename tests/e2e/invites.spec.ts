import { Page } from '@playwright/test';
import { PASSWORD, card, expect, newEmail, openMenu, row, test } from './fixtures';

// Inviting somebody, what a member can do, and somebody who leaves.
const dialog = (page: Page, name: string | RegExp) => page.getByRole('dialog', { name });
const opened = (page: Page) => page.evaluate(() => document.documentElement.dataset['opened'] ?? '');
/** As when the user comes back to the window; without it the app looks by itself every 30 seconds. */
const comeBack = (page: Page) => page.evaluate(() => window.dispatchEvent(new Event('focus')));
const NOT_VALID = /\/auth\/(invite|reset)\/open$/;

test('Sam invites Ana, both see each other work, Ana is removed, is out at once, and the name stays', async ({ page, account, guest, watch }) => {
  test.setTimeout(60_000);
  watch.expect(401, /\/api\/v1\//); // once Ana is removed
  await account.put('/auth/me', { name: 'Sam' });
  const company = (await account.post('/companies', { name: 'Cobblewick Roofing', source: 7, phone: '704-555-0170' })).id;
  const email = newEmail();

  await page.goto('/settings');
  await page.getByRole('link', { name: 'Open Team' }).click();
  await expect(page.getByText('You work here alone now.')).toBeVisible();
  await page.getByRole('button', { name: 'Invite somebody' }).click();
  await dialog(page, 'Invite somebody').getByLabel(/^Their email/).fill(email);
  await dialog(page, 'Invite somebody').getByRole('button', { name: 'Make the link' }).click();
  const link = dialog(page, 'Give them this link');
  const address = await link.getByLabel('Link', { exact: true }).inputValue();
  expect(new URL(address).pathname + new URL(address).search).toBe('/join'); // the secret is only after the #
  await link.getByRole('link', { name: 'Open in my email app' }).click();
  expect(decodeURIComponent(await opened(page))).toMatch(new RegExp(`^mailto:${email}[^]*${address.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`));
  await link.getByRole('button', { name: 'I have it' }).click();
  await expect(card(page, 'Open invites')).toContainText(email);
  await expect(page.locator('body')).not.toContainText(new URL(address).hash.slice(1));

  // Sam goes on working, alone.
  await page.goto('/companies');
  await expect(page.locator('[name="inCharge"]')).toHaveCount(0);

  // Ana joins.
  const urls: string[] = [];
  guest.on('request', (r) => urls.push(r.url()));
  await guest.goto(address);
  await expect(guest.getByRole('main')).toContainText('Sam invited you to work at Pat & Co, as a member.');
  await expect(guest.getByLabel('Email')).toHaveValue(email);
  await expect(guest.getByLabel('Email')).not.toBeEditable();
  await guest.getByLabel('Your name').fill('Ana');
  await guest.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await guest.getByRole('button', { name: 'Join', exact: true }).click();
  await expect(dialog(guest, 'Your work is on Today')).toBeVisible();
  await expect(guest).toHaveURL('/');
  expect(urls.filter((u) => u.includes(new URL(address).hash.slice(1)))).toEqual([]);
  for (const title of ['After each call, write what happened', 'Your team sees what you do', 'Your replies stay private']) {
    await guest.getByRole('button', { name: 'Next' }).click();
    await expect(dialog(guest, title)).toBeVisible();
  }
  await guest.getByRole('button', { name: 'Start' }).click();
  await expect(card(guest, 'Getting started')).toContainText('of 4 done');
  await expect(card(guest, 'Getting started')).not.toContainText('address');

  // Sam's screen becomes a team's, without signing in again.
  await comeBack(page);
  await expect(page.getByRole('main').getByRole('combobox', { name: 'In charge' })).toBeVisible();

  await guest.goto(`/companies/${company}`);
  await guest.getByRole('main').getByRole('link', { name: /^Call Cobblewick/ }).first().click();
  await dialog(guest, 'What happened?').getByRole('button', { name: 'Called, no answer' }).click();
  await expect(card(guest, 'Timeline')).toContainText('You called');
  await account.post('/activities', { type: 4, direction: 3, summary: 'Closed on Mondays', companyId: company });
  await guest.reload();
  await expect(card(guest, 'Timeline')).toContainText('Sam wrote a note');
  await page.goto('/companies');
  await expect(row(page, 'Cobblewick Roofing')).toContainText('In charge: Ana');

  // Ana leaves.
  await page.goto('/team');
  await page.getByRole('button', { name: 'Change: Ana' }).click();
  await page.getByRole('button', { name: 'Remove from the team' }).click();
  const remove = dialog(page, 'Remove Ana from the team?');
  await expect(remove).toContainText('Ana has 1 customer');
  await page.mouse.click(3, 3); // outside: it stays
  await expect(remove).toBeVisible();
  await remove.getByLabel(/^Who gets them/).selectOption('You');
  await remove.getByRole('button', { name: 'Remove from the team' }).click();
  await expect(page.getByText('Ana is no longer on the team.')).toBeVisible();
  await expect(card(page, 'Removed')).toContainText('Ana');

  await guest.getByRole('link', { name: 'Companies', exact: true }).first().click();
  await expect(guest.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await guest.getByLabel('Email').fill(email);
  await guest.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await guest.getByRole('button', { name: 'Sign in' }).click();
  await expect(guest.getByRole('alert')).toBeVisible();

  // Alone again: nothing of a team, but what Ana did still has the name.
  await page.goto(`/companies/${company}`);
  await expect(card(page, 'Timeline')).toContainText('Ana called');
  await expect(page.locator('[name="inCharge"]')).toHaveCount(0);
  await expect(page.getByRole('main')).not.toContainText(/You wrote|in charge/i);
  expect((await account.get<{ company: { inChargeUserId: string } }>(`/companies/${company}`)).company.inChargeUserId).toBe((await account.get<{ userId: string }>('/auth/me')).userId);

  await page.goto('/team');
  await page.getByRole('button', { name: 'Bring back: Ana' }).click();
  await dialog(page, 'Bring Ana back?').getByRole('button', { name: 'Bring back' }).click();
  await expect(card(page, 'People and roles')).toContainText('Ana');
  await guest.getByRole('button', { name: 'Sign in' }).click();
  await expect(guest.getByRole('heading', { name: 'Companies', level: 1 })).toBeVisible(); // where Ana was
  await expect(row(guest, 'Cobblewick Roofing')).toBeVisible();
});

test('a member has no button that ends in an error, and a new role counts at once', async ({ page, account, ana }) => {
  const company = (await account.post('/companies', { name: 'Cobblewick', source: 7 })).id;
  const person = (await account.post('/people', { name: 'Odette', companyId: company, source: 7 })).id;
  const deal = (await account.post('/deals', { title: 'New sign', companyId: company })).id;
  await account.post('/activities', { type: 4, direction: 3, summary: 'By Sam', companyId: company });
  await ana.account.post('/activities', { type: 4, direction: 3, summary: 'By Ana', companyId: company });
  await account.post('/tasks', { title: 'From Sam', companyId: company, assignedToUserId: ana.account.userId });
  await ana.account.post('/tasks', { title: 'From Ana', companyId: company });
  const p = ana.page;

  for (const [url, what] of [[`/companies/${company}`, 'company'], [`/people/${person}`, 'person'], [`/deals/${deal}`, 'deal']]) {
    await p.goto(url);
    await expect(p.getByRole('main').getByRole('button', { name: 'Edit', exact: true })).toBeVisible();
    await expect(p.getByRole('button', { name: `Delete ${what}` })).toHaveCount(0);
    await page.goto(url);
    await expect(page.getByRole('button', { name: `Delete ${what}` })).toBeVisible();
  }
  await p.goto(`/companies/${company}`);
  const timeline = card(p, 'Timeline').getByRole('listitem');
  await expect(timeline.filter({ hasText: 'By Ana' }).getByRole('button', { name: /^Delete/ })).toHaveCount(1);
  await expect(timeline.filter({ hasText: 'By Sam' }).getByRole('button', { name: /^Delete/ })).toHaveCount(0);
  for (const [title, times] of [['From Ana', 1], ['From Sam', 0]] as const) {
    await p.getByRole('button', { name: `More for: ${title}` }).click();
    await expect(p.getByRole('button', { name: 'Change name, date or who does it' })).toBeVisible();
    await expect(p.getByRole('group', { name: `More for: ${title}` }).getByRole('button', { name: 'Delete' })).toHaveCount(times);
    await p.keyboard.press('Escape');
  }

  await p.goto('/companies');
  await expect(p.getByRole('button', { name: 'New company' })).toBeVisible();
  await expect(p.getByRole('link', { name: 'Import' })).toHaveCount(0);
  await p.goto('/companies/import');
  await expect(p.getByText('Only a manager can import a list.')).toBeVisible();
  await expect(p.getByRole('button', { name: 'Choose files' })).toHaveCount(0);
  await p.goto('/settings');
  await expect(card(p, 'Account')).toContainText('Only a manager can change these.');
  await expect(card(p, 'AI').getByLabel('Use AI')).toBeDisabled();
  await expect(p.getByRole('button', { name: 'New template' })).toBeVisible();
  await p.getByRole('link', { name: 'Open Team' }).click();
  await expect(card(p, 'What the team is doing')).toContainText('Sam');
  await expect(card(p, 'People and roles')).toHaveCount(0);
  await expect(p.getByRole('main')).not.toContainText('@');
  await expect(p.getByRole('main').getByRole('button', { name: /Invite|Change|New link|Cancel/ })).toHaveCount(0);

  // Sam makes Ana a manager, and then steps down.
  await page.goto('/team');
  await expect(page.getByRole('button', { name: 'Change: Sam' })).toHaveCount(0); // the only one
  await page.getByRole('button', { name: 'Change: Ana' }).click();
  await page.getByRole('button', { name: 'Make a manager' }).click();
  await dialog(page, 'Make Ana a manager?').getByRole('button', { name: 'Make a manager' }).click();
  await expect(page.getByText('Ana is a manager now.')).toBeVisible();
  await comeBack(p);
  await expect(p.getByRole('button', { name: 'Invite somebody' })).toBeVisible();
  await page.getByRole('button', { name: 'Change: Sam' }).click();
  await page.getByRole('button', { name: 'Make a member' }).click();
  await dialog(page, 'Make yourself a member?').getByRole('button', { name: 'Make a member' }).click();
  await expect(page.getByText('Only a manager can invite people')).toBeVisible();
});

test('a link for a new password: the old one stops working, and the link too', async ({ page, account, ana, guest, watch }) => {
  watch.expect(404, NOT_VALID);
  watch.expect(422, /\/auth\/reset$/);
  const NEW = 'An0ther-Horse-Battery';
  void account;
  await page.goto('/team');
  await page.getByRole('button', { name: 'Change: Ana' }).click();
  await page.getByRole('button', { name: 'Link for a new password' }).click();
  const address = await dialog(page, 'Give them this link').getByLabel('Link', { exact: true }).inputValue();
  await page.getByRole('button', { name: 'I have it' }).click();
  await expect(card(page, 'People and roles')).toContainText('A link for a new password is open until');

  await guest.goto(address);
  await expect(guest.getByRole('main')).toContainText('Hello, Ana.');
  await guest.getByRole('textbox', { name: 'New password' }).fill('short');
  await guest.getByRole('button', { name: 'Save and sign in' }).click();
  await expect(guest.getByRole('textbox', { name: 'New password' })).toHaveAttribute('aria-invalid', 'true');
  await guest.getByRole('textbox', { name: 'New password' }).fill(NEW);
  await guest.getByRole('button', { name: 'Save and sign in' }).click();
  await expect(guest.getByRole('heading', { name: /^Good / })).toBeVisible();

  // Used once. Whoever is signed in signs out first, and stays on the link.
  await guest.goto(address);
  await guest.getByRole('button', { name: 'Sign out and open the link' }).click();
  await expect(guest.getByRole('alert')).toContainText("This link doesn't work.");
  await expect(guest).toHaveURL(address);
  await guest.getByRole('link', { name: 'Go to sign-in' }).click();
  await guest.getByLabel('Email').fill(ana.account.email);
  await guest.getByRole('textbox', { name: 'Password' }).fill(NEW);
  await guest.getByRole('button', { name: 'Sign in' }).click();
  await openMenu(guest);
  await expect(guest.getByText('Ana', { exact: true }).first()).toBeVisible();
});

test('an old or cancelled invite says what to do; a new link works again', async ({ page, account, guest, watch }) => {
  watch.expect(404, NOT_VALID);
  const email = newEmail();
  const first = await account.invite(email);
  await account.linksGetTooOld();
  await guest.goto(`/join#${first}`);
  await expect(guest.getByRole('alert')).toContainText('Ask the person who gave it to you for a new one.');

  await page.goto('/team');
  await expect(card(page, 'Open invites')).toContainText('The link is too old. Make a new one.');
  await page.getByRole('button', { name: `New link: ${email}` }).click();
  const second = await dialog(page, 'Give them this link').getByLabel('Link', { exact: true }).inputValue();
  await page.getByRole('button', { name: 'Copy link' }).click();
  await expect(page.getByText(/Link copied\.|couldn't be copied/)).toBeVisible();
  await page.getByRole('button', { name: 'I have it' }).click();
  await guest.goto(second); // in the same tab
  await expect(guest.getByRole('main')).toContainText('invited you to work at');

  await page.getByRole('button', { name: `Cancel invite: ${email}` }).click();
  await dialog(page, 'Cancel this invite?').getByRole('button', { name: 'Cancel invite' }).click();
  await expect(card(page, 'Open invites')).toHaveCount(0);
  watch.expect(404, /\/auth\/invite\/accept$/);
  await guest.getByLabel('Your name').fill('Ana');
  await guest.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await guest.getByRole('button', { name: 'Join', exact: true }).click();
  await expect(guest.getByRole('alert')).toContainText("This link doesn't work.");
});
