import { Page } from '@playwright/test';
import { Account, card, expect, isoDay, test } from './fixtures';

const OPT_OUT = 'Not interested? Reply "no thanks" and I won\'t write again.';
const panel = (page: Page) => page.getByRole('dialog', { name: 'Write message' });
const happened = (page: Page) => page.getByRole('dialog', { name: 'What happened?' });
const opened = (page: Page): Promise<string | undefined> => page.evaluate(() => document.documentElement.dataset['opened']);
/** It opens once the server has checked the message. */
const openedNow = async (page: Page): Promise<string> => {
  await expect(happened(page)).toBeVisible();
  return (await opened(page))!;
};

async function rod(account: Account): Promise<string> {
  const company = await account.post('/companies', { name: 'Acme & Sons', source: 7 });
  await account.post('/people', { name: 'Rod (Rodrick) Pennywhistle', companyId: company.id, email: 'rod@acme.example', linkedInUrl: 'https://www.linkedin.com/in/sample-rod', source: 7 });
  const { items } = await account.get<{ items: { id: string }[] }>('/people');
  await account.put(`/companies/${company.id}/primary-contact`, { personId: items[0].id });
  return company.id;
}

test('starter templates, then an email: the exact text, with the footer the app adds', async ({ page, account, watch }) => {
  watch.expect(422, /\/messages\/check$/);
  const id = await rod(account);
  await account.useProfile();
  await page.goto(`/companies/${id}`);
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByRole('button', { name: 'Add starter templates' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  await expect(panel(page).getByLabel('Subject')).toHaveValue('A question about Acme & Sons');
  await expect(panel(page).getByRole('region', { name: 'The app adds this under your message' })).toContainText(`12 Main St\nMapleton, NC 28000\n\n${OPT_OUT}`, { useInnerText: true });
  const text = panel(page).getByLabel('Message', { exact: true });
  await expect(text).toHaveValue(/^Hi Rod,/);
  await expect(panel(page)).not.toContainText('Draft with AI'); // off until a manager turns it on
  await expect(panel(page)).toContainText('AI is off.');
  await text.fill('Hi Rod,\n\n50% off? No: just a question & a hello from {Someone}.');
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  await expect(panel(page).getByRole('alert')).toContainText('{Someone}');
  expect(await opened(page)).toBeUndefined();
  await text.fill('Hi Rod,\n\n50% off? No: just a question & a hello.');
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();

  const body = `Hi Rod,\r\n\r\n50% off? No: just a question & a hello.\r\n\r\n12 Main St\r\nMapleton, NC 28000\r\n\r\n${OPT_OUT}`;
  expect(await openedNow(page)).toBe(`mailto:rod@acme.example?subject=A%20question%20about%20Acme%20%26%20Sons&body=${encodeURIComponent(body)}`);

  await expect(happened(page).getByRole('button', { name: 'Email', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(happened(page).getByRole('textbox', { name: 'Or write what happened' })).toHaveValue('Sent an email: A question about Acme & Sons');
  await expect(happened(page).getByLabel('Remind me to follow up')).toBeChecked();
  await expect(happened(page).getByLabel('Follow up on')).toHaveValue(isoDay(7));
  await happened(page).getByRole('button', { name: 'Save', exact: true }).click();
  await expect(card(page, 'Timeline')).toContainText('Sent an email: A question about Acme & Sons');
  await expect(card(page, 'Tasks')).toContainText('Follow up with Rod');
});

test('a LinkedIn message is copied, and the profile opens', async ({ page, account, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await account.post('/templates/starters', {});
  await page.goto(`/companies/${await rod(account)}`);
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption('LinkedIn first message');
  const text = "Hi Rod, I'm Pat Owner from Pat & Co. I'd be glad to connect with you here.";
  await expect(panel(page).getByLabel('Message', { exact: true })).toHaveValue(text);
  await expect(panel(page)).toContainText(`${text.length} characters`);
  await expect(panel(page)).not.toContainText(OPT_OUT);
  await panel(page).getByRole('button', { name: 'Copy and open LinkedIn' }).click();
  await expect(happened(page).getByRole('button', { name: 'LinkedIn', exact: true })).toHaveAttribute('aria-pressed', 'true');
  expect(await page.evaluate(() => navigator.clipboard.readText())).toBe(text);
  expect(await openedNow(page)).toBe('https://www.linkedin.com/in/sample-rod');
  await expect(happened(page).getByRole('textbox', { name: 'Or write what happened' })).toHaveValue('Sent a LinkedIn message');
});

test('{Observation}: sending waits until I wrote it myself', async ({ page, account }) => {
  await account.useProfile();
  await account.post('/templates/starters', {});
  await page.goto(`/companies/${await rod(account)}`);
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  await expect(panel(page).getByRole('button', { name: 'Open in my email' })).toBeDisabled();
  const mine = panel(page).getByLabel('What did you notice about this company?');
  await mine.fill('   ');
  await expect(panel(page).getByRole('button', { name: 'Open in my email' })).toBeDisabled();
  await mine.fill('Your porch on Oak Street looks great.');
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  const url = new URL(await openedNow(page));
  expect(url.searchParams.get('body')).toContain("Hi Rod,\r\n\r\nYour porch on Oak Street looks great.\r\n\r\nI'm Pat Owner, from Pat & Co. We build simple tools for small shops.\r\n\r\nIs there");
  expect(url.searchParams.get('body')).not.toContain('{');
});

test('Draft with AI: my instruction, an undo, still my observation, and the plain template when a draft is not good', async ({ page, account, watch }) => {
  watch.expect(503, /\/draft$/);
  await account.useProfile();
  await account.useAi();
  await account.post('/templates/starters', {});
  await page.goto(`/companies/${await rod(account)}`);
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  const text = panel(page).getByLabel('Message', { exact: true });
  await expect(text).toHaveValue(/the right fit/);
  const instruction = panel(page).getByLabel('Anything to mention?');
  const draft = panel(page).getByRole('button', { name: 'Draft with AI' });
  await instruction.fill('we met at the chamber lunch');
  await draft.click();
  await expect(panel(page)).toContainText('Here is a draft.');
  await expect(text).toHaveValue(/^Hi Rod,\n\n\{Observation\}\n\nOne more thing: we met at the chamber lunch\./);
  await expect(panel(page)).toContainText(OPT_OUT);
  await expect(panel(page).getByRole('button', { name: 'Open in my email' })).toBeDisabled();

  await panel(page).getByRole('button', { name: 'Undo the draft' }).click();
  await expect(text).toHaveValue(/the right fit/);
  await instruction.fill('[ai invents]');
  await draft.click();
  await expect(panel(page)).toContainText('so this is the plain template');
  await expect(text).toHaveValue(/the right fit/);
  await expect(text).not.toHaveValue(/9,999/);
  await text.fill('My own version.');
  await instruction.fill('[ai down]');
  await draft.click();
  await expect(panel(page).getByRole('alert')).toContainText('Your message is as it was.');
  await expect(text).toHaveValue('My own version.');
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  expect(await openedNow(page)).toContain('My%20own%20version.');
});

test('from Today: a text too long is copied instead', async ({ page, account, context }) => {
  await context.grantPermissions(['clipboard-read', 'clipboard-write']);
  await account.useProfile();
  await account.post('/templates/starters', {});
  const id = await rod(account);
  await account.post('/activities', { type: 2, direction: 1, summary: 'Wrote', companyId: id, occurredUtc: new Date(Date.now() - 8 * 86_400_000).toISOString() });
  await page.goto('/');
  await card(page, 'Do this first').getByRole('button', { name: 'Write message to Acme & Sons' }).click();
  await panel(page).getByLabel('Template').selectOption('7-day follow-up');
  const long = 'A long story. '.repeat(200).trim();
  await panel(page).getByLabel('Message', { exact: true }).fill(long);
  await expect(panel(page)).toContainText('too long to hand over to your mail app');
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  await expect(happened(page)).toBeVisible();
  expect(await openedNow(page)).toBe('mailto:rod@acme.example?subject=Following%20up');
  // The clipboard of Windows ends lines with CR LF.
  expect((await page.evaluate(() => navigator.clipboard.readText())).replace(/\r\n/g, '\n')).toBe(`${long}\n\n12 Main St\nMapleton, NC 28000\n\n${OPT_OUT}`);
});

test('templates in Settings: add, refuse an unknown placeholder, change, delete', async ({ page, account, watch }) => {
  void account;
  watch.expect(422, /\/templates$/);
  await page.goto('/settings');
  const list = card(page, 'Message templates');
  await list.getByRole('button', { name: 'New template' }).click();
  const form = page.getByRole('dialog', { name: 'New template' });
  await form.getByLabel(/^Name/).fill('Thanks');
  await form.getByLabel(/^Subject/).fill('Thank you, {FirstName}');
  await form.getByLabel(/^Message/).fill('Hi {Frist}, thank you.');
  await form.getByRole('button', { name: 'Save template' }).click();
  await expect(form.locator('.bd-error').first()).toContainText('{Frist}');
  await expect(form.getByLabel(/^Message/)).toBeFocused();
  await form.getByLabel(/^Message/).fill('Hi {FirstName}, thank you.');
  await form.getByRole('button', { name: 'Save template' }).click();
  await expect(form).toHaveCount(0);
  await expect(list.getByRole('listitem')).toContainText('Thanks');

  await list.getByRole('button', { name: 'Edit: Thanks' }).click();
  await page.getByRole('dialog').getByLabel('For').selectOption('LinkedIn');
  await page.getByRole('dialog').getByRole('button', { name: 'Save template' }).click();
  await expect(list.getByRole('listitem')).toContainText('Hi {FirstName}, thank you.');
  await list.getByRole('button', { name: 'Delete: Thanks' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click();
  await expect(list.getByRole('button', { name: 'Add starter templates' })).toBeVisible();
});
