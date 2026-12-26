import { Page } from '@playwright/test';
import { Account, card, dayLabel, expect, test } from './fixtures';
import { oldObservation } from './screens';

const OPT_OUT = 'Not interested? Reply "no thanks" and I won\'t write again.';
const NOTICED = 'Your new sign is easy to read from the road.';
const CHECK = /\/api\/v1\/messages\/check$/;
const SEND = /\/api\/v1\/emails$/;
const panel = (page: Page) => page.getByRole('dialog', { name: 'Write message' });
const send = (page: Page) => panel(page).getByRole('button', { name: 'Send', exact: true });
const noticed = (page: Page) => panel(page).getByLabel('What did you notice about this company?');
const whole = (page: Page) => panel(page).getByRole('region', { name: 'What will be sent' });
const today = (): string => new Intl.DateTimeFormat('en-US', { timeZone: 'America/New_York', month: 'short', day: 'numeric' }).format(new Date());

async function andrea(account: Account): Promise<string> {
  const company = await account.post('/companies', { name: 'Acme & Sons', source: 7 });
  const person = await account.post('/people', { name: 'Andrea Díaz', companyId: company.id, email: 'andrea@acme.example', source: 7 });
  await account.put(`/companies/${company.id}/primary-contact`, { personId: person.id });
  await account.post('/templates/starters', {});
  await account.useMailbox();
  return company.id;
}

const choose = async (page: Page, template: string): Promise<void> => {
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption(template);
};

test('what I noticed: written on the company page, already in the first email, then marked as used', async ({ page, account, watch }) => {
  watch.expect(409, SEND);
  await page.goto(`/companies/${await andrea(account)}`);
  const about = card(page, 'What you noticed');
  await about.getByRole('button', { name: 'Write what you noticed' }).click();
  await about.getByLabel('What did you notice about this company?').fill(NOTICED);
  await about.getByRole('button', { name: 'Save' }).click();
  await expect(about).toContainText(`${NOTICED}Written ${dayLabel(0)}. Not used in a message yet.`);

  await choose(page, 'First email');
  await expect(noticed(page)).toHaveValue(NOTICED);
  await expect(panel(page).getByRole('region', { name: 'The app adds this under your message' })).toContainText(`12 Main St\nMapleton, NC 28000\n\n${OPT_OUT}`, { useInnerText: true });
  const shown = await whole(page).locator('.whole').textContent();
  expect(shown).toBe(
    `Hi Andrea,\n\n${NOTICED}\n\nI'm Pat Owner, from Pat & Co. We build simple tools for small shops.\n\nIs there something at Acme & Sons we could help with? ` +
    `If so, I'd be glad to talk. If we're not the right fit, I'll tell you.\n\nThanks,\nPat Owner\nPat & Co · patandco.example\n\n12 Main St\nMapleton, NC 28000\n\n${OPT_OUT}`);
  await send(page).click();
  await expect(page.getByText('Email sent to Andrea Díaz.')).toBeVisible();
  await expect(about).toContainText(`You used this on ${today()} with Andrea.`);
  await card(page, 'Timeline').getByRole('button', { name: 'Show message' }).click();
  await expect(card(page, 'Timeline')).toContainText(shown!, { useInnerText: true });

  // Again: it says so, and asks.
  await choose(page, 'First email');
  await expect(panel(page)).toContainText(`You used this on ${today()} with Andrea.`);
  await send(page).click();
  const recent = page.getByRole('dialog', { name: /^You emailed/ });
  const used = page.getByRole('dialog', { name: /^You used this on/ });
  await expect(recent.or(used)).toBeVisible();
  for (let i = 0; i < 2; i++) {
    const question = (await used.isVisible()) ? used : recent;
    await question.getByRole('button', { name: /Use it again|Send anyway/ }).click();
    await expect(question).toHaveCount(0);
    if (i === 0) await expect(recent.or(used)).toBeVisible();
  }
  await expect(panel(page)).toHaveCount(0);

  // Another text is new.
  await about.getByRole('button', { name: 'Edit what you noticed' }).click();
  await about.getByLabel('What did you notice about this company?').fill('You added a second truck.');
  await about.getByRole('button', { name: 'Save' }).click();
  await expect(about).toContainText('Not used in a message yet.');
});

test('written in the message instead, it is kept, and marked when I log what my own mail app sent', async ({ page, account }) => {
  await page.goto(`/companies/${await andrea(account)}`);
  await choose(page, 'First email');
  await noticed(page).fill(NOTICED);
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  const happened = page.getByRole('dialog', { name: 'What happened?' });
  await expect(happened).toBeVisible();
  const about = card(page, 'What you noticed');
  await expect(about).toContainText('Not used in a message yet.'); // opened is not sent
  await happened.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(about).toContainText(`You used this on ${today()} with Andrea.`);
});

test('more than 60 days old: nothing leaves until I say it is still true', async ({ page, account }) => {
  const company = await andrea(account);
  await account.put(`/companies/${company}/observation`, { text: NOTICED });
  await oldObservation(page);
  await page.goto(`/companies/${company}`);
  await choose(page, 'First email');
  await expect(panel(page)).toContainText('You wrote this on Jan 5.');
  await expect(send(page)).toBeDisabled();
  await expect(panel(page).getByRole('button', { name: 'Open in my email app' })).toBeDisabled();

  // A template that doesn't use it is not held back.
  await panel(page).getByLabel('Template').selectOption('7-day follow-up');
  await expect(panel(page).getByLabel('Still true')).toHaveCount(0);
  await expect(send(page)).toBeEnabled();

  await panel(page).getByLabel('Template').selectOption('First email');
  await panel(page).getByLabel('Still true').check();
  await expect(panel(page)).toContainText('It has today’s date now.');
  await page.unrouteAll();
  await send(page).click();
  await expect(page.getByText('Email sent to Andrea Díaz.')).toBeVisible();
});

test('everything that is missing is named together, each with the way to fix it', async ({ page, account }) => {
  const company = await andrea(account);
  await account.useProfile({ whatWeDo: '', postalAddress: '' });
  await page.goto(`/companies/${company}`);
  await choose(page, 'First email');
  const missing = panel(page).getByRole('status').filter({ hasText: 'Before this can go out, it needs:' });
  await expect(missing.getByRole('listitem')).toHaveText(['What you noticed', 'What we do', 'Your postal address']);
  await expect(send(page)).toBeDisabled();
  await expect(panel(page).getByRole('button', { name: 'Open in my email app' })).toBeDisabled();
  await missing.getByRole('button', { name: 'What you noticed' }).click();
  await expect(noticed(page)).toBeFocused();
  await noticed(page).fill(NOTICED);
  await expect(missing.getByRole('listitem')).toHaveText(['What we do', 'Your postal address']);

  await missing.getByRole('link', { name: 'What we do' }).click();
  await expect(page).toHaveURL('/settings#whatWeDo');
  await expect(panel(page)).toHaveCount(0);
  const form = card(page, 'Account');
  await expect(form.getByLabel(/^What we do/)).toBeFocused();
  await form.getByLabel(/^What we do/).fill('We fix signs.');
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();

  await page.goto(`/companies/${company}`);
  await choose(page, 'First email');
  await expect(noticed(page)).toHaveValue(NOTICED); // kept
  await expect(missing.getByRole('listitem')).toHaveText(['Your postal address']);
  await missing.getByRole('link', { name: 'Your postal address' }).click();
  await expect(form.getByLabel(/^Postal address/)).toBeFocused();

  // LinkedIn needs no address.
  await page.goto(`/companies/${company}`);
  await choose(page, 'LinkedIn first message');
  await expect(missing).toHaveCount(0);
  await expect(panel(page).getByRole('button', { name: 'Copy the message' })).toBeEnabled();
});

test('a word I never use: it only asks, for Send and for my own mail app', async ({ page, account, watch }) => {
  watch.expect(409, SEND);
  watch.expect(409, CHECK);
  const company = await andrea(account);
  await account.useProfile({ neverUseWords: ['developer'] });
  await page.goto(`/companies/${company}`);
  await choose(page, '7-day follow-up');
  const text = panel(page).getByLabel('Message', { exact: true });
  await text.fill('Hi Andrea, are you the Developer of the site?');
  const question = page.getByRole('dialog', { name: 'This message says "developer".' });

  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  await expect(question).toContainText('Send anyway?');
  await question.getByRole('button', { name: 'Cancel' }).click();
  await expect(text).toHaveValue('Hi Andrea, are you the Developer of the site?');
  expect(await page.evaluate(() => document.documentElement.dataset['opened'])).toBeUndefined();

  await send(page).click();
  await question.getByRole('button', { name: 'Send anyway' }).click();
  await expect(page.getByText('Email sent to Andrea Díaz.')).toBeVisible();
});

test('"Use exactly as written" takes the AI button away, and I can still change the message', async ({ page, account }) => {
  const company = await andrea(account);
  await account.useAi();
  await page.goto('/settings');
  await page.getByRole('button', { name: 'Edit: 7-day follow-up' }).click();
  await page.getByRole('dialog').getByLabel('Use exactly as written').check();
  await page.getByRole('dialog').getByRole('button', { name: 'Save template' }).click();
  await expect(page.getByRole('dialog')).toHaveCount(0);

  await page.goto(`/companies/${company}`);
  await choose(page, 'First email');
  await expect(panel(page).getByRole('button', { name: 'Draft with AI' })).toBeVisible();
  await panel(page).getByLabel('Template').selectOption('7-day follow-up');
  await expect(panel(page)).toContainText('used exactly as written');
  await expect(panel(page).getByRole('button', { name: 'Draft with AI' })).toHaveCount(0);
  await expect(panel(page).getByLabel('Anything to mention?')).toHaveCount(0);
  await panel(page).getByLabel('Message', { exact: true }).fill('Changed by hand.');
  await send(page).click();
  await expect(page.getByText('Email sent to Andrea Díaz.')).toBeVisible();
});

test('a template with its own address says that the app adds it, and {PostalAddress} is refused', async ({ page, account, watch }) => {
  watch.expect(422, /\/templates$/);
  await account.useProfile();
  await account.post('/templates', { name: 'Older', channel: 1, subject: 'Hello', body: 'Hi {FirstName},\n\n12 Main St\nMapleton, NC 28000' });
  await page.goto('/settings');
  const list = card(page, 'Message templates');
  await expect(list).toContainText('The app now adds these by itself. You can delete them here.');
  await list.getByRole('button', { name: 'New template' }).click();
  const form = page.getByRole('dialog', { name: 'New template' });
  await form.getByLabel(/^Name/).fill('New');
  await form.getByLabel(/^Subject/).fill('Hello');
  await form.getByLabel(/^Message/).fill('Hi\n{PostalAddress}');
  await form.getByRole('button', { name: 'Save template' }).click();
  await expect(form.locator('.bd-error').first()).toContainText('The app adds your address by itself.');
});
