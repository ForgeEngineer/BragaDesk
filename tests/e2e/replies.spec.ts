import { Page } from '@playwright/test';
import { Account, card, expect, test } from './fixtures';

// The mailbox is made up (Dev__FakeMail). What a message says in brackets is what comes back at the next check.
interface Who { company: string; person: string }

const window = (page: Page) => page.getByRole('dialog', { name: /^(Message from|Your email came back|Automatic reply)/ });
const write = (page: Page) => page.getByRole('dialog', { name: 'Write message' });
const notice = (page: Page) => page.locator('bd-toasts');
const activity = (page: Page) => page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: /^Activity/ });

async function odette(account: Account): Promise<Who> {
  const company = (await account.post('/companies', { name: 'Cobblewick', source: 7 })).id;
  const person = (await account.post('/people', { name: 'Odette Díaz', companyId: company, email: 'odette@cobblewick.example', source: 7 })).id;
  await account.put(`/companies/${company}/primary-contact`, { personId: person });
  await account.post('/templates/starters', {});
  await account.useMailbox();
  return { company, person };
}

const email = (account: Account, who: Who, comesBack: string): Promise<unknown> =>
  account.post('/emails', {
    key: crypto.randomUUID(), companyId: who.company, personId: who.person, to: 'odette@cobblewick.example', subject: 'Your website',
    body: `Hi Odette. ${comesBack}`, includeFooter: true, followUp: true, evenIfRecent: true,
  });

/** What the server does by itself every five minutes. */
const check = (account: Account): Promise<unknown> => account.post('/mailbox/check', {});

test('a reply arrives while I am on another page: I see it, open it, answer it, and it leaves Today', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail reply: Sounds good. The plan is attached. See https://evil.example/login]');
  await page.goto('/deals');
  await expect(page.getByRole('heading', { level: 1, name: 'Deals' })).toBeVisible();
  await page.waitForLoadState('networkidle');
  await check(account);

  await expect(notice(page)).toContainText('Odette Díaz at Cobblewick replied', { timeout: 20_000 });
  await expect(activity(page)).toContainText('1 new');
  await notice(page).getByRole('button', { name: 'Open' }).click();

  await expect(window(page)).toContainText('Sounds good.');
  await expect(window(page)).toContainText('Re: Your website');
  await expect(window(page)).toContainText('floor-plan.pdf');
  await expect(window(page)).toContainText('Open it in your mailbox');
  await expect(window(page).locator('a[href*="evil.example"]')).toHaveCount(0);
  await expect(window(page)).not.toContainText('Hi Odette.');
  await window(page).getByRole('button', { name: 'Show earlier messages' }).click();
  await expect(window(page)).toContainText('Hi Odette.');
  await page.keyboard.press('Escape');
  await expect(activity(page)).not.toContainText('new');

  await page.goto('/');
  const first = page.getByRole('region', { name: 'Do this first' });
  await expect(first).toContainText('Odette Díaz replied');
  await expect(first).toContainText('Sounds good. The plan is attached.');
  await expect(first.getByRole('button', { name: 'Email Odette Díaz' })).toHaveCount(0); // Reply is that email
  await first.getByRole('button', { name: 'Reply to Odette Díaz' }).click();
  await expect(write(page).getByLabel('Subject')).toHaveValue('Re: Your website');
  await expect(write(page).getByLabel('Add my address and the opt-out sentence')).not.toBeChecked();
  await write(page).getByLabel('Message', { exact: true }).fill('Great, talk on Tuesday.');
  await expect(write(page).getByRole('region', { name: 'What will be sent' })).not.toContainText('12 Main St');
  await write(page).getByRole('button', { name: 'Send', exact: true }).click();
  await expect(page.getByText('Email sent to Odette Díaz.')).toBeVisible();
  await expect(page.getByText("You're all caught up")).toBeVisible();

  await page.goto(`/companies/${who.company}`);
  const timeline = card(page, 'Timeline');
  await expect(timeline).toContainText('Replied by email');
  await expect(timeline).toContainText('Answered by email');
  await expect(card(page, 'Tasks')).not.toContainText('Sounds good');
});

test('"no thanks" marks Do not contact by itself, says so, and Undo takes it back', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail reply: No thanks]');
  await page.goto(`/companies/${who.company}`);
  await expect(page.getByRole('heading', { level: 1, name: 'Cobblewick' })).toBeVisible();
  await page.waitForLoadState('networkidle');
  await check(account);

  await expect(notice(page)).toContainText('Odette Díaz at Cobblewick said no thanks. Marked Do not contact.', { timeout: 20_000 });
  await expect(page.getByRole('main').getByRole('button', { name: 'Write message' })).toHaveCount(0);
  await notice(page).getByRole('button', { name: 'Undo' }).click();
  await expect(notice(page)).toContainText('Cobblewick can be contacted again.');
  await expect(page.getByRole('main').getByRole('button', { name: 'Write message' })).toBeVisible();
});

test('a less clear no changes nothing and asks', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail reply: No thanks, but call me in March]');
  await check(account);
  await page.goto('/activity');
  const news = page.getByRole('region', { name: 'New messages' });
  await expect(news).toContainText('Needs your answer');
  await news.getByRole('button', { name: /^Open/ }).click();
  await expect(window(page)).toContainText('Do they want you to stop writing?');
  await window(page).getByRole('button', { name: "No, they don't" }).click();
  await expect(window(page)).not.toContainText('Do they want you to stop writing?');
  await expect(window(page).getByRole('button', { name: 'Reply', exact: true })).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(news).toHaveCount(0);
});

test('an address that does not work: told, on Today, and on the person', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail bounce]');
  await page.goto('/deals');
  await expect(page.getByRole('heading', { level: 1, name: 'Deals' })).toBeVisible();
  await page.waitForLoadState('networkidle');
  await check(account);
  await expect(notice(page)).toContainText("came back: this address doesn't work", { timeout: 20_000 });

  await page.goto('/');
  const first = page.getByRole('region', { name: 'Do this first' });
  await expect(first).toContainText("This address doesn't work: your email to Odette Díaz came back");
  await first.getByRole('link', { name: 'Fix the address: Cobblewick' }).click();
  await expect(card(page, 'Contact details')).toContainText("This address doesn't work");
  await expect(card(page, 'Timeline')).toContainText("It came back: they didn't get it.");

  await page.getByRole('button', { name: 'Edit', exact: true }).click();
  await page.getByRole('dialog').getByLabel('Email').fill('odette.diaz@cobblewick.example');
  await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click();
  await expect(card(page, 'Contact details')).not.toContainText("This address doesn't work");
});

test('an answer from another address offers to add the person; an automatic one is only shown', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail automatic: I am away until January][mail other: Odette left, write to me]');
  await check(account);
  await page.goto('/activity');
  await expect(page.getByRole('main')).toContainText('Automatic reply');
  await expect(activity(page)).toContainText('1 new');
  await page.getByRole('region', { name: 'New messages' }).getByRole('button', { name: /^Open/ }).click();
  await expect(window(page).getByLabel(/^Name/)).toHaveValue('Jordan Other');
  await window(page).getByRole('button', { name: 'Add this person' }).click();
  await expect(page.getByText('Jordan Other is added.')).toBeVisible();
  await page.goto(`/companies/${who.company}`);
  await expect(card(page, 'People')).toContainText('Jordan Other');
});

test('answered from another program: They replied goes away by itself', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail reply: Can you call me?][mail elsewhere]');
  await check(account);
  await page.goto('/');
  await expect(page.getByRole('region', { name: 'Do this first' })).toContainText('Odette Díaz replied');
  await check(account);
  await page.reload();
  await expect(page.getByText("You're all caught up")).toBeVisible();
});

test('Settings: check now, notifications off to begin with, and disconnecting asks about the saved messages', async ({ page, account }) => {
  const who = await odette(account);
  await email(account, who, '[mail reply: Words to delete]');
  await page.goto('/settings');
  const settings = card(page, 'Email');
  await expect(settings).toContainText('Not checked yet.');
  await expect(settings.getByLabel('Show browser notifications when someone replies')).not.toBeChecked();
  await settings.getByRole('button', { name: 'Check now' }).click();
  await expect(settings).toContainText('Last checked:');
  await expect(notice(page)).toContainText('Odette Díaz at Cobblewick replied');

  await settings.getByRole('button', { name: 'Disconnect' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Disconnect' }).click();
  await expect(page.getByRole('dialog')).toContainText('1 message from your mailbox is saved here.');
  await page.getByRole('dialog').getByRole('button', { name: 'Delete them' }).click();
  await expect(settings).toContainText('Not connected.');
  await page.goto(`/companies/${who.company}`);
  await card(page, 'Timeline').getByRole('button', { name: 'Show message' }).first().click();
  await expect(window(page)).toContainText('You deleted this message');
});
