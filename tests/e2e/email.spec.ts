import { Page } from '@playwright/test';
import { Account, card, expect, isoDay, test } from './fixtures';

// The mail server is made up (Dev__FakeMail): nothing here ever reaches a real one.
const OPT_OUT = 'Not interested? Reply "no thanks" and I won\'t write again.';
const SEND = /\/api\/v1\/emails$/;
const panel = (page: Page) => page.getByRole('dialog', { name: 'Write message' });
const text = (page: Page) => panel(page).getByLabel('Message', { exact: true });
const send = (page: Page) => panel(page).getByRole('button', { name: 'Send', exact: true });
const unknown = (page: Page) => page.getByRole('alert', { name: 'Was this email sent?' });

/** Odette, main contact of a company, and the mailbox to write from. */
async function odette(account: Account, mailbox: object = {}): Promise<{ company: string; person: string }> {
  const company = await account.post('/companies', { name: 'Acme & Sons', source: 7 });
  const person = await account.post('/people', { name: 'Odette Díaz', companyId: company.id, email: 'odette@acme.example', source: 7 });
  await account.put(`/companies/${company.id}/primary-contact`, { personId: person.id });
  await account.post('/templates/starters', {});
  await account.useMailbox(mailbox);
  return { company: company.id, person: person.id };
}

/** Sent before the page opens. */
const sent = (account: Account, who: { company: string; person: string }, body = 'Hello.'): Promise<unknown> =>
  account.post('/emails', {
    key: crypto.randomUUID(), companyId: who.company, personId: who.person, to: 'odette@acme.example', subject: 'Earlier', body,
    includeFooter: false, followUp: false, evenIfRecent: true,
  });

async function write(page: Page, company: string, body: string): Promise<void> {
  await page.goto(`/companies/${company}`);
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  await expect(text(page)).toHaveValue(/^Hi Odette/);
  await text(page).fill(body);
}

const emailsInTimeline = async (account: Account, who: { company: string }): Promise<number> =>
  (await account.get<{ totalCount: number }>(`/activities?companyId=${who.company}&type=2`)).totalCount;

test('what I type in the settings stays when a slow answer comes in after it', async ({ page, account }) => {
  void account;
  let [asked, goOn] = [0, (): void => {}];
  const slow = new Promise<void>((resolve) => (goOn = resolve));
  await page.route(/\/api\/v1\/mailbox$/, async (route) => {
    if (asked++ > 0) await slow; // the form opens with the first answer
    await route.continue();
  });
  await page.goto('/settings');
  const address = card(page, 'Email').getByLabel(/^Email address/);
  await address.fill('made-up@gmail.com');
  await expect.poll(() => asked).toBeGreaterThan(1);
  const answered = page.waitForResponse(/\/api\/v1\/mailbox$/);
  goOn();
  await (await answered).finished();
  await page.waitForTimeout(300); // time to do it wrong
  await expect(address).toHaveValue('made-up@gmail.com');
});

test('connect a mailbox: suggested servers, a plain answer for each part, a test email, disconnect', async ({ page, account }) => {
  void account;
  await page.goto('/settings');
  const email = card(page, 'Email');
  await expect(email).toContainText('Not connected.');
  await email.getByLabel(/^Email address/).fill('made-up@gmail.com');
  await email.getByRole('button', { name: 'Suggest servers' }).click();
  await expect(email.getByLabel(/^Outgoing server/)).toHaveValue('smtp.gmail.com');
  await expect(email.getByLabel(/^Incoming server/)).toHaveValue('imap.gmail.com');
  await expect(email.getByLabel(/^Username/)).toHaveValue('made-up@gmail.com');

  await email.getByRole('button', { name: 'Save and test' }).click();
  await expect(email).toContainText('Write the password.');
  await email.getByLabel(/^Mailbox password/).fill('wrong password');
  await email.getByRole('button', { name: 'Save and test' }).click();
  const result = email.getByRole('list', { name: 'Result of the test' });
  await expect(result.getByRole('listitem').first()).toContainText('does not work');

  await email.getByLabel(/^Mailbox password/).fill('mailbox secret');
  await email.getByLabel(/^Incoming server/).fill('closed.example.com');
  await email.getByRole('button', { name: 'Save and test' }).click();
  await expect(result.getByRole('listitem').first()).toContainText('works');
  await expect(result.getByRole('listitem').nth(1)).toContainText('does not work');
  await expect(email).toContainText('Connected as made-up@gmail.com. 0 of 20 sent today.');
  await expect(email.getByLabel(/^Mailbox password/)).toHaveValue('');

  await email.getByRole('button', { name: 'Send me a test email' }).click();
  await expect(page.getByText('Test email sent to made-up@gmail.com.')).toBeVisible();
  await expect(email).toContainText('1 of 20 sent today.');

  await email.getByRole('button', { name: 'Disconnect' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Disconnect' }).click();
  await expect(email).toContainText('Not connected.');
  await expect(email.getByRole('button', { name: 'Send me a test email' })).toHaveCount(0);
});

test('a first email: all of it is shown before, then it is in the timeline with its reminder', async ({ page, account }) => {
  const who = await odette(account);
  await page.goto(`/companies/${who.company}`);
  await page.getByRole('button', { name: 'Write message' }).click();
  await panel(page).getByLabel('Template').selectOption('First email');
  const all = panel(page).getByRole('region', { name: 'What will be sent' });
  await expect(all).toContainText('Pat Owner (pat@patandco.example)');
  await expect(all).toContainText('Odette Díaz (odette@acme.example)');
  await expect(all).toContainText('A question about Acme & Sons');
  await expect(all).toContainText('12 Main St');
  await expect(all).toContainText(OPT_OUT);
  await expect(panel(page)).toContainText('0 of 20 sent today.');
  await expect(panel(page).getByLabel('Add my address and the opt-out sentence')).toHaveCount(0); // not a choice yet

  await expect(send(page)).toBeDisabled();
  await panel(page).getByLabel('What did you notice about this company?').fill('Your porch on Oak Street looks great.');
  await expect(all).toContainText('Your porch on Oak Street looks great.');
  await expect(panel(page).getByRole('button', { name: 'Open in my email app' })).toBeVisible();
  await expect(panel(page).getByLabel('Remind me to follow up')).toBeChecked();
  await expect(panel(page).getByLabel('Remind me on')).toHaveValue(isoDay(7));
  await send(page).click();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  await expect(panel(page)).toHaveCount(0);

  const timeline = card(page, 'Timeline');
  await expect(timeline).toContainText('Sent an email: A question about Acme & Sons');
  await expect(card(page, 'Tasks')).toContainText('Follow up with Odette Díaz');
  await expect(timeline).not.toContainText('Your porch');
  await timeline.getByRole('button', { name: 'Show message' }).click();
  await expect(timeline).toContainText('Your porch on Oak Street looks great.');
  await expect(timeline).toContainText(OPT_OUT);
  await timeline.getByRole('button', { name: 'Hide message' }).click();
  await expect(timeline).not.toContainText('Your porch');

  await page.goto('/activity');
  await page.getByRole('button', { name: 'Show message' }).click();
  await expect(page.getByRole('main')).toContainText('Your porch on Oak Street looks great.');
});

test('a double click on Send sends once, and no reminder when the box is cleared', async ({ page, account }) => {
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, one question.');
  await panel(page).getByLabel('Remind me to follow up').uncheck();
  await send(page).dblclick();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  expect(await emailsInTimeline(account, who)).toBe(1);
  expect((await account.get<{ sentToday: number }>('/mailbox')).sentToday).toBe(1);
  await expect(card(page, 'Tasks')).not.toContainText('Follow up with');
});

test('a reload in the middle of sending: the timeline shows it, also when it was read a moment too early', async ({ page, account }) => {
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, one question.');
  const asked = page.waitForRequest((r) => SEND.test(r.url()) && r.method() === 'POST');
  await send(page).click();
  await asked;
  await page.waitForTimeout(150);
  let early: string | undefined;
  await page.route('**/timeline?*', async (r) => {
    if (early) return r.continue();
    early = JSON.stringify({ items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0 }); // as it was before
    await r.fulfill({ contentType: 'application/json', body: early });
  });
  await page.route('**/emails/by-key/*', async (r) => {
    await new Promise((done) => setTimeout(done, 1500)); // it is sent and in the timeline by then
    await r.continue();
  });
  await page.reload();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  expect(early).toBeDefined();
  await expect(card(page, 'Timeline')).toContainText('Sent an email: A question about Acme & Sons');
});

test('a reload in the middle of sending: it is sent once, and the page says so', async ({ page, account }) => {
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, one question.');
  const asked = page.waitForRequest((r) => SEND.test(r.url()) && r.method() === 'POST');
  await send(page).click();
  await asked;
  await page.waitForTimeout(150); // it has arrived there, and the made-up server takes 400 ms
  await page.reload();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  await expect(card(page, 'Timeline')).toContainText('Sent an email: A question about Acme & Sons');
  expect(await emailsInTimeline(account, who)).toBe(1);
});

test('a reload, and the server does not know the message yet: pressing Send again does not send it twice', async ({ page, account, watch }) => {
  watch.expect(404, /\/emails\/by-key\//);
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, one question.');
  // As when the message is still on its way there while the page already asks about it.
  await page.route(/\/emails\/by-key\//, (route) => route.fulfill({ status: 404, json: { code: 'not_found' } }), { times: 1 });
  // It goes out, and the page is still waiting for the answer when it is loaded again.
  await page.route(SEND, async (route) => void (await route.fetch()), { times: 1 });
  await send(page).click();
  await expect.poll(() => emailsInTimeline(account, who)).toBe(1);
  await page.reload();
  await expect(panel(page).getByRole('alert')).toContainText('This was not sent yet');
  await expect(text(page)).toHaveValue('Hi Odette, one question.');
  await send(page).click();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  expect(await emailsInTimeline(account, who)).toBe(1);
  expect((await account.get<{ sentToday: number }>('/mailbox')).sentToday).toBe(1);
});

test('refused: it says why, keeps my text, and the corrected message goes out', async ({ page, account }) => {
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, my own words. [mail refused]');
  await send(page).click();
  await expect(panel(page).getByRole('alert')).toContainText('Not sent.');
  await expect(panel(page).getByRole('alert')).toBeInViewport({ ratio: 1 });
  await expect(text(page)).toHaveValue('Hi Odette, my own words. [mail refused]');
  expect(await emailsInTimeline(account, who)).toBe(0);
  await text(page).fill('Hi Odette, my own words.');
  await send(page).click();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  expect(await emailsInTimeline(account, who)).toBe(1);
});

test('no answer from the server: my text stays, and pressing Send again does not send it twice', async ({ page, account, watch }) => {
  watch.expect(502, /\/emails/);
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, one question.');
  // The email goes out, but its answer never reaches the page, and neither does the first question about it.
  let lose = 2;
  await page.route(/\/api\/v1\/emails(\/by-key\/.*)?$/, async (route) => {
    if (lose-- <= 0) return route.continue();
    if (route.request().method() === 'POST') await route.fetch();
    await route.fulfill({ status: 502, body: '' });
  });
  await send(page).click();
  await expect(panel(page).getByRole('alert')).toContainText('the same message never goes out twice');
  await expect(text(page)).toHaveValue('Hi Odette, one question.');
  await send(page).click();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  expect(await emailsInTimeline(account, who)).toBe(1);
  expect((await account.get<{ sentToday: number }>('/mailbox')).sentToday).toBe(1);
});

for (const again of [false, true]) test(`unknown outcome: I choose "${again ? 'Send again' : 'It was sent'}"`, async ({ page, account }) => {
  const who = await odette(account);
  await write(page, who.company, `Hi Odette, one question. [mail lost] ${crypto.randomUUID()}`);
  await send(page).click();
  await expect(unknown(page)).toContainText('Look in the Sent folder');
  await expect(unknown(page)).toContainText('Odette Díaz (odette@acme.example)');
  await expect(unknown(page).getByRole('button', { name: 'It was sent' })).toBeVisible();
  await expect(unknown(page).getByRole('button', { name: 'Send again' })).toBeVisible();
  expect(await emailsInTimeline(account, who)).toBe(0); // nothing is claimed before I say so
  await page.reload();
  await unknown(page).getByRole('button', { name: again ? 'Send again' : 'It was sent' }).click();
  await expect(unknown(page)).toHaveCount(0);
  await expect(card(page, 'Timeline')).toContainText('Sent an email: A question about Acme & Sons');
  await expect(card(page, 'Tasks')).toContainText('Follow up with Odette Díaz');
  expect(await emailsInTimeline(account, who)).toBe(1);
  expect((await account.get<{ sentToday: number }>('/mailbox')).sentToday).toBe(1); // the one I said was not sent does not count
});

test('emailed recently: it asks first, and No sends nothing', async ({ page, account, watch }) => {
  watch.expect(409, SEND);
  const who = await odette(account);
  await sent(account, who);
  await write(page, who.company, 'Hi Odette, one more thing.');
  await send(page).click();
  const question = page.getByRole('dialog', { name: 'You emailed Odette today.' });
  await expect(question).toContainText('Send anyway?');
  await question.getByRole('button', { name: 'Cancel' }).click();
  await expect(text(page)).toHaveValue('Hi Odette, one more thing.');
  expect(await emailsInTimeline(account, who)).toBe(1);
  await send(page).click();
  await question.getByRole('button', { name: 'Send anyway' }).click();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  expect(await emailsInTimeline(account, who)).toBe(2);
});

test('the daily limit: Send is off and says why', async ({ page, account }) => {
  const who = await odette(account, { dailyLimit: 1 });
  await sent(account, who);
  await write(page, who.company, 'Hi Odette, one more thing.');
  await expect(panel(page)).toContainText('1 of 1 sent today.');
  await expect(panel(page)).toContainText('You reached your limit of 1 email for today.');
  await expect(send(page)).toBeDisabled();
  await expect(panel(page).getByRole('button', { name: 'Open in my email app' })).toBeVisible();
});

test('after a reply, my address and the opt-out sentence are my choice, off to begin with', async ({ page, account }) => {
  const who = await odette(account);
  await account.post('/activities', { type: 2, direction: 2, summary: 'Asked for a price', companyId: who.company, personId: who.person });
  await write(page, who.company, 'Hi Odette, here it is.');
  const all = panel(page).getByRole('region', { name: 'What will be sent' });
  await expect(all).toContainText('Hi Odette, here it is.');
  await expect(panel(page).getByLabel('Add my address and the opt-out sentence')).not.toBeChecked();
  await expect(all).not.toContainText(OPT_OUT);
  await panel(page).getByLabel('Add my address and the opt-out sentence').check();
  await expect(all).toContainText(OPT_OUT);
});

test('Do not contact set after the window was opened still blocks', async ({ page, account, watch }) => {
  watch.expect(409, /\/api\/v1\/(emails(\/compose.*)?|messages\/context.*)$/);
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette, one question.');
  await expect(send(page)).toBeEnabled();
  await account.put(`/people/${who.person}/do-not-contact`, { doNotContact: true });
  await send(page).click();
  await expect(panel(page).getByRole('alert')).toContainText('Do Not Contact');
  await expect(send(page)).toHaveCount(0);
  await expect(panel(page).getByRole('button', { name: /^Open in my email/ })).toHaveCount(0);
  await expect(text(page)).toHaveValue('Hi Odette, one question.');
  expect(await emailsInTimeline(account, who)).toBe(0);
});

test('no copy in the Sent folder: still sent, with a small notice', async ({ page, account }) => {
  const who = await odette(account);
  await write(page, who.company, 'Hi Odette. [mail no copy]');
  await send(page).click();
  await expect(page.getByText(/copy/i).filter({ visible: true }).first()).toBeVisible();
  await expect(card(page, 'Timeline')).toContainText('Sent an email: A question about Acme & Sons');
});

test('without a mailbox everything is as before: the message opens in my own mail app', async ({ page, account }) => {
  const who = await odette(account);
  await account.send('DELETE', '/mailbox');
  await write(page, who.company, 'Hi Odette, one question.');
  await expect(send(page)).toHaveCount(0);
  await panel(page).getByRole('button', { name: 'Open in my email app' }).click();
  await expect(page.getByRole('dialog', { name: 'What happened?' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.dataset['opened'])).toContain('mailto:odette@acme.example?subject=');
});
