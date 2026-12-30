import { Page } from '@playwright/test';
import { Account, card, expect, test } from './fixtures';

// "Check mail" in the menu. The mailbox is made up (Dev__FakeMail); what a message says in brackets is what comes back.
const button = (page: Page) => page.getByRole('button', { name: 'Check mail' });
const notice = (page: Page) => page.locator('bd-toasts');
const reply = (page: Page) => page.getByRole('dialog', { name: /^Message from/ });

async function withMailbox(account: Account): Promise<string> {
  await account.useMailbox();
  return (await account.post('/companies', { name: 'Cobblewick', source: 7, email: 'hello@cobblewick.example' })).id;
}

const comesBack = (account: Account, companyId: string, what: string): Promise<unknown> =>
  account.post('/emails', {
    key: crypto.randomUUID(), companyId, to: 'hello@cobblewick.example', subject: 'Hello', body: `Hi. ${what}`, includeFooter: true, followUp: false, evenIfRecent: true,
  });

test('it is on every page, only with a mailbox, and says when there is nothing new', async ({ page, account }) => {
  await page.goto('/');
  await expect(page.locator('bd-check-line')).toContainText('not connected');
  await expect(button(page)).toHaveCount(0);

  await withMailbox(account);
  for (const url of ['/', '/companies', '/people', '/deals', '/activity', '/team', '/settings', '/about']) {
    await page.goto(url);
    await expect(button(page)).toBeInViewport({ ratio: 1 });
  }
  await button(page).click();
  await expect(notice(page).getByText('Nothing new')).toBeVisible();
  // The place where messages appear is read out.
  await expect(notice(page).locator('[aria-live], [role=status], [role=alert]').first()).toBeAttached();
});

test('the button is under the logo on a computer, and in the top bar on a phone', async ({ page, account }, info) => {
  await withMailbox(account);
  await page.goto('/companies');
  await expect(button(page)).toBeVisible();
  const [logo, own, menu] = await Promise.all([page.locator('.brand'), button(page), page.getByRole('navigation', { name: 'Main' }).getByRole('link', { name: 'Today' })].map((l) => l.boundingBox()));
  if (info.project.name === 'desktop') {
    await expect(button(page)).toHaveText('Check mail');
    expect(own!.y).toBeGreaterThanOrEqual(logo!.y + logo!.height - 1);
    expect(own!.y + own!.height).toBeLessThanOrEqual(menu!.y);
    expect(own!.x).toBeLessThan(200);
  } else {
    await page.setViewportSize({ width: 320, height: 700 });
    const [bar, small] = await Promise.all([page.locator('.brand').boundingBox(), button(page).boundingBox()]);
    expect(Math.abs(small!.y + small!.height / 2 - bar!.y - bar!.height / 2)).toBeLessThan(6);
    expect(Math.min(small!.width, small!.height)).toBeGreaterThanOrEqual(44);
    await expect(page.locator('.brand')).toHaveAccessibleName('BragaDesk');
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320);
  }
});

test('the icon turns while it looks, unless the person prefers less motion', async ({ page, account }) => {
  await withMailbox(account);
  let go = (): void => undefined;
  let asked = 0;
  await page.route('**/mailbox/check', async (r) => { asked++; await new Promise<void>((done) => (go = done)); await r.continue(); });
  const turning = () => button(page).locator('bd-icon').evaluate((e) => {
    const style = getComputedStyle(e);
    return style.animationName !== 'none' && parseFloat(style.animationDuration) > 0.5 && style.animationIterationCount === 'infinite';
  });
  await page.goto('/companies');
  expect(await turning()).toBe(false);
  await button(page).click();
  await expect.poll(turning).toBe(true);
  await expect(page.getByRole('status').filter({ hasText: 'Checking your mail…' })).toBeAttached();
  await button(page).click({ force: true }); // a second press does nothing
  expect(asked).toBe(1);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await expect.poll(turning).toBe(false);
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  await expect.poll(turning).toBe(true);
  go();
  await expect(notice(page).getByText('Nothing new')).toBeVisible();
  expect(await turning()).toBe(false);
});

test('"2 new replies" opens them one after the other, the page shows them, and what I was typing stays', async ({ page, account }) => {
  const company = await withMailbox(account);
  await page.goto('/activity');
  await expect(page.getByRole('main')).not.toContainText('Tuesday is fine');
  await comesBack(account, company, '[mail reply: Yes, call me]');
  await comesBack(account, company, '[mail reply: Tuesday is fine]');
  await button(page).click();
  const found = notice(page).getByRole('button', { name: '2 new replies' });
  await expect(found).toBeVisible();
  await expect(page.getByRole('main')).toContainText('Tuesday is fine'); // without a reload
  await expect(notice(page)).not.toContainText('Cobblewick replied'); // one message, not three

  // Somebody who is writing down a call presses the notice.
  await page.goto('/');
  await comesBack(account, company, '[mail reply: One more thing]');
  await comesBack(account, company, '[mail reply: And another]');
  const box = page.getByRole('main').getByRole('textbox', { name: 'What happened?' });
  await box.fill('Talked to Odette about the shelves');
  await button(page).click();
  await found.click();
  await expect(reply(page)).toBeVisible();
  await reply(page).getByRole('button', { name: /^Next message/ }).click();
  await expect(reply(page).getByRole('button', { name: /^Next message/ })).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(reply(page)).toHaveCount(0);
  await expect(box).toHaveValue('Talked to Odette about the shelves');
  await expect(found).toHaveCount(0); // read now
});

// The page and the button ask for the news at the same moment, and either answer can be the first.
for (const late of [0, 1]) test(`what is found is said once, whichever answer comes first (${late + 1} of 2)`, async ({ page, account }) => {
  const company = await withMailbox(account);
  await page.goto('/companies');
  await page.waitForLoadState('networkidle');
  await comesBack(account, company, '[mail reply: Yes, call me]');
  let count = 0;
  let pressed = false;
  page.on('response', (r) => { if (r.url().endsWith('/mailbox/check')) pressed = true; });
  await page.route('**/replies/news', async (r) => {
    if (pressed && count++ === late) await new Promise((done) => setTimeout(done, 1500));
    await r.continue();
  });
  await button(page).click();
  await expect(notice(page).getByRole('button', { name: '1 new reply' })).toBeVisible();
  await expect.poll(() => count).toBeGreaterThanOrEqual(2);
  await page.waitForTimeout(2000);
  await expect(notice(page).getByRole('button', { name: 'Open' })).toHaveCount(0);
  await expect(notice(page)).not.toContainText('Cobblewick replied');
});

test('a new reply does not close a window or lose what is written in it', async ({ page, account }) => {
  const company = await withMailbox(account);
  await page.goto('/companies');
  await page.getByRole('button', { name: 'New company' }).click();
  const form = page.getByRole('dialog', { name: 'New company' });
  await form.getByLabel('City').fill('Belmont');
  await comesBack(account, company, '[mail reply: Yes]');
  await account.post('/mailbox/check', {});
  await expect(notice(page)).toContainText('replied', { timeout: 20_000 });
  await expect(form.getByLabel('City')).toHaveValue('Belmont');
});

test('somebody who said no is a message of its own, with Undo', async ({ page, account }) => {
  const company = await withMailbox(account);
  await comesBack(account, company, '[mail reply: No thanks]');
  await page.goto('/companies');
  await button(page).click();
  await expect(notice(page)).toContainText('Cobblewick said no thanks. Marked Do not contact.');
  await notice(page).getByRole('button', { name: 'Undo' }).click();
  await expect(notice(page)).toContainText('can be contacted again');
});

test('it says what went wrong, and "Check now" in Settings is still there', async ({ page, account }) => {
  await account.useMailbox({ imapHost: 'closed.example.com' });
  await page.goto('/companies');
  await button(page).click();
  await expect(notice(page).getByRole('button').first()).toBeVisible();
  const said = (await account.get<{ checkProblem: string }>('/mailbox')).checkProblem;
  expect(said.length).toBeGreaterThan(10);
  await expect(notice(page)).toContainText(said);
  await page.goto('/settings');
  await expect(card(page, 'Email').getByRole('button', { name: 'Check now' })).toBeVisible();
});

test('it looks only in the mailbox of the person who presses it', async ({ page, account, ana }) => {
  const company = await withMailbox(account);
  await comesBack(account, company, '[mail reply: For Sam only]');
  await ana.account.useOwnMailbox();
  await ana.page.goto('/companies');
  await button(ana.page).click();
  await expect(notice(ana.page).getByText('Nothing new')).toBeVisible();
  expect((await account.get<{ lastCheckedUtc: string | null }>('/mailbox')).lastCheckedUtc).toBeNull();
  await page.goto('/companies');
  await button(page).click();
  await expect(notice(page).getByRole('button', { name: '1 new reply' })).toBeVisible();
});
