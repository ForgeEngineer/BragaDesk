import { Locator, Page } from '@playwright/test';
import { Account, card, expect, isoDay, row, test } from './fixtures';

// The test browser hides scroll bars, which is how the bug got through: here they are real, and a mouse drags them.
test.use({ launchOptions: { ignoreDefaultArgs: ['--hide-scrollbars'] } });

interface Ids { company: string; person: string; deal: string }

async function data(account: Account): Promise<Ids> {
  const company = (await account.post('/companies', { name: 'Acme Roofing', source: 7, email: 'office@acme.example' })).id;
  const person = (await account.post('/people', { name: 'Ana Ruiz', companyId: company, email: 'ana@acme.example', source: 7 })).id;
  const deal = (await account.post('/deals', { title: 'New roof', companyId: company })).id;
  await account.post('/tasks', { title: 'Send photos', dueOn: isoDay(0), companyId: company });
  await account.post('/templates/starters', {});
  await account.useMailbox();
  await account.useAi();
  await account.post('/emails', {
    key: crypto.randomUUID(), companyId: company, personId: person, to: 'ana@acme.example', subject: 'Photos', body: 'Hi. [mail other: Ana left, write to me instead.]',
    includeFooter: true, followUp: false, evenIfRecent: true,
  });
  await account.post('/mailbox/check', {});
  return { company, person, deal };
}

interface Window {
  title: string;
  /** Its main button. */
  main: string;
  url: (ids: Ids) => string;
  open: (page: Page) => Promise<unknown>;
  type: (dialog: Locator) => Promise<unknown>;
}

const main = (page: Page) => page.getByRole('main');
const field = (label: string | RegExp) => (dialog: Locator) => dialog.getByLabel(label).first().fill('My own words');
/** Every window of the app that has a field. A new one belongs here. */
const WINDOWS: Window[] = [
  { title: 'Write message', main: 'Send', url: (i) => `/companies/${i.company}`, type: (d) => d.getByLabel('Message', { exact: true }).fill('My own words'), open: async (p) => {
    await main(p).getByRole('button', { name: 'Write message' }).click();
    await p.getByRole('dialog').getByLabel('Template').selectOption('First email');
  } },
  { title: 'What happened?', main: 'Save', url: (i) => `/companies/${i.company}`, type: field(/what happened/i), open: (p) => main(p).getByRole('button', { name: 'What happened?' }).click() },
  { title: 'What happened?', main: 'Continue', url: (i) => `/companies/${i.company}`, type: field('In your own words'), open: (p) => p.getByRole('button', { name: 'Write what happened' }).click() },
  { title: 'Is this right?', main: 'Looks right', url: () => '/', type: field('Your words'), open: async (p) => {
    await main(p).getByRole('textbox', { name: 'What happened?' }).fill('Talked to Ana, wants the roof repair, quote by Friday, budget around $4,800');
    await main(p).getByRole('button', { name: 'Continue' }).click();
    await p.getByRole('dialog').getByRole('button', { name: 'Edit what happened' }).click();
  } },
  { title: 'New company', main: 'Save', url: () => '/companies', type: field('City'), open: (p) => p.getByRole('button', { name: 'New company' }).click() },
  { title: 'Edit company', main: 'Save', url: (i) => `/companies/${i.company}`, type: field('City'), open: (p) => p.getByRole('button', { name: 'Edit', exact: true }).click() },
  { title: 'New person', main: 'Save', url: (i) => `/companies/${i.company}`, type: field('Job title'), open: (p) => p.getByRole('button', { name: 'Add person' }).click() },
  { title: 'Edit person', main: 'Save', url: (i) => `/people/${i.person}`, type: field('Job title'), open: (p) => p.getByRole('button', { name: 'Edit', exact: true }).click() },
  { title: 'New deal', main: 'Save', url: () => '/deals', type: field(/^What the deal is about/), open: (p) => p.getByRole('button', { name: 'New deal' }).click() },
  { title: 'Edit deal', main: 'Save', url: (i) => `/deals/${i.deal}`, type: field(/^What the deal is about/), open: (p) => p.getByRole('button', { name: 'Edit', exact: true }).click() },
  { title: 'Mark this', main: 'Mark as lost', url: (i) => `/deals/${i.deal}`, type: (d) => d.getByRole('textbox').first().fill('My own words'), open: (p) => p.getByRole('button', { name: 'Mark lost' }).click() },
  { title: 'What is', main: 'Add', url: () => '/deals', type: (d) => d.getByRole('textbox').first().fill('My own words'), open: (p) => p.getByRole('button', { name: /^Add one/ }).first().click() },
  { title: 'Change task', main: 'Save', url: (i) => `/companies/${i.company}`, type: (d) => d.getByRole('textbox').first().fill('My own words'), open: async (p) => {
    await p.getByRole('button', { name: 'More for: Send photos' }).click();
    await p.getByRole('button', { name: 'Change name or date' }).click();
  } },
  { title: 'Message from', main: 'Reply', url: () => '/activity', type: (d) => d.getByLabel(/^Name/).fill('My own words'), open: async (p) => {
    await p.getByRole('button', { name: /^Open: / }).click();
    await expect(p.getByRole('dialog').getByRole('button', { name: 'Add this person' })).toBeVisible();
  } },
  { title: 'Add a task', main: 'Save task', url: () => '/', type: field(/^What to do/), open: (p) => p.getByRole('button', { name: 'Add a task' }).click() },
  { title: 'Invite somebody', main: 'Make the link', url: () => '/team', type: field(/^Their email/), open: (p) => p.getByRole('button', { name: 'Invite somebody' }).click() },
  { title: 'New template', main: 'Save template', url: () => '/settings', type: field(/^Name/), open: (p) => p.getByRole('button', { name: 'New template' }).click() },
];

const front = (page: Page, title: string) => page.getByRole('dialog', { name: title });
const question = (page: Page) => page.getByRole('dialog', { name: 'Close without saving?' });

/** The point the user presses to drag the scroll bar, or null when the window does not scroll. */
const bar = (dialog: Locator): Promise<{ x: number; y: number; bottom: number } | null> =>
  dialog.evaluate((d) => {
    if (d.scrollHeight <= d.clientHeight) return null;
    const box = d.getBoundingClientRect();
    const width = d.offsetWidth - d.clientWidth;
    return { x: box.right - width / 2 - 1, y: box.top + 32, bottom: box.bottom - 4 };
  });

const inSight = async (button: Locator): Promise<void> => {
  await expect(button).toBeInViewport({ ratio: 1 });
  // Really there to press: nothing lies over it.
  expect(await button.evaluate((b) => {
    const r = b.getBoundingClientRect();
    return b.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
  })).toBe(true);
};

for (const w of WINDOWS) {
  test(`"${w.title}" (${w.main}) @desktop: scroll bar, clicks and drags outside never close it; Escape, Close and Cancel ask first`, async ({ page, account }) => {
    await page.setViewportSize({ width: 1280, height: 330 });
    await page.goto(w.url(await data(account)));
    await w.open(page);
    const dialog = front(page, w.title);
    await expect(dialog).toBeVisible();
    await w.type(dialog);

    const at = await bar(dialog);
    if (at) {
      await dialog.evaluate((d) => d.scrollTo(0, 0));
      await page.mouse.move(at.x, at.y);
      await page.mouse.down();
      await page.mouse.move(at.x, at.bottom, { steps: 8 });
      expect(await dialog.evaluate((d) => d.scrollTop), 'the drag scrolled it').toBeGreaterThan(0);
      await page.mouse.up();
      await expect(dialog).toBeVisible();
    } else expect(['Mark this', 'What is', 'Change task', 'What happened?'], 'these are short enough').toContain(w.title);

    const box = (await dialog.boundingBox())!;
    await page.mouse.click(5, 100); // outside
    await page.mouse.move(box.x + 60, box.y + 30); // from inside to outside, as when selecting text
    await page.mouse.down();
    await page.mouse.move(5, 100, { steps: 4 });
    await page.mouse.up();
    await expect(dialog).toBeVisible();
    await expect(question(page)).toHaveCount(0);

    for (const leave of [
      () => page.keyboard.press('Escape'),
      () => dialog.getByRole('button', { name: 'Close', exact: true }).click(),
      ...((await dialog.getByRole('button', { name: 'Cancel', exact: true }).count()) ? [() => dialog.getByRole('button', { name: 'Cancel', exact: true }).click()] : []),
    ]) {
      await leave();
      await expect(question(page)).toBeVisible();
      await question(page).getByRole('button', { name: 'Keep writing' }).click();
      await expect(question(page)).toHaveCount(0);
      await expect(dialog).toBeVisible();
    }
    await page.keyboard.press('Escape');
    await question(page).getByRole('button', { name: 'Close', exact: true }).last().click();
    await expect(page.getByRole('dialog')).toHaveCount(0);
  });

  test(`"${w.title}" (${w.main}) @desktop: its main button and Close are in sight at every size`, async ({ page, account }) => {
    await page.goto(w.url(await data(account)));
    await w.open(page);
    const dialog = front(page, w.title);
    for (const [width, height] of [[320, 568], [390, 844], [844, 390], [900, 700], [1280, 800], [1920, 1080]]) {
      await page.setViewportSize({ width, height });
      for (const top of [0, 100_000]) {
        await dialog.evaluate((d, y) => d.scrollTo(0, y), top);
        await inSight(dialog.getByRole('button', { name: w.main, exact: true }).last());
        await inSight(dialog.getByRole('button', { name: 'Close', exact: true }));
      }
    }
  });
}

test('nothing typed: Escape closes at once; changed and changed back too', async ({ page, account }) => {
  const { company } = await data(account);
  await page.goto(`/companies/${company}`);
  const edit = page.getByRole('button', { name: 'Edit', exact: true });
  await edit.click();
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  await edit.click();
  const name = page.getByRole('dialog').getByLabel('Company name');
  await name.fill('Other');
  await name.fill('Acme Roofing');
  await page.keyboard.press('Escape');
  await expect(page.getByRole('dialog')).toHaveCount(0);
  // Escape twice in a row: the first asks, the second keeps the window. Nothing is lost by pressing too often.
  await edit.click();
  await name.fill('Other');
  await page.keyboard.press('Escape');
  await expect(question(page)).toBeVisible();
  await page.keyboard.press('Escape');
  await expect(question(page)).toHaveCount(0);
  await expect(name).toHaveValue('Other');
});

test('the menu: six places, and an old link still opens the right one', async ({ page, account }) => {
  const { company, person } = await data(account);
  await page.goto('/');
  const menu = page.getByRole('navigation').filter({ visible: true });
  await expect(menu.getByRole('link')).toHaveText([/^Today/, 'Companies', 'People', 'Deals', 'Activity', 'Team']);
  for (const [name, url] of [['Companies', '/companies'], ['People', '/people']]) {
    await menu.getByRole('link', { name, exact: true }).click();
    await expect(page).toHaveURL(url);
    await expect(page.getByRole('heading', { level: 1, name, exact: true })).toBeVisible();
    await expect(menu.getByRole('link', { name, exact: true })).toHaveAttribute('aria-current', 'page');
    await expect(menu.locator('[aria-current="page"]')).toHaveCount(1);
  }
  await page.goto(`/people/${person}`);
  await expect(page.getByRole('heading', { level: 1, name: 'Ana Ruiz' })).toBeVisible();
  await page.goto(`/companies/${company}`);
  await expect(menu.locator('[aria-current="page"]')).toHaveText('Companies');
});

test('the bottom bar holds its six items at 320 px @desktop', async ({ page, account }) => {
  void account;
  await page.setViewportSize({ width: 320, height: 640 });
  await page.goto('/companies');
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  const boxes = await page.getByRole('navigation').filter({ visible: true }).getByRole('link').evaluateAll((all) => all.map((a) => {
    const text = document.createRange();
    text.selectNodeContents(a);
    return { left: a.getBoundingClientRect().left, right: a.getBoundingClientRect().right, height: a.getBoundingClientRect().height, width: a.getBoundingClientRect().width, textLeft: text.getBoundingClientRect().left, textRight: text.getBoundingClientRect().right };
  }));
  expect(boxes).toHaveLength(6);
  for (const b of boxes) {
    expect(b.height).toBeGreaterThanOrEqual(44);
    expect(b.width).toBeGreaterThanOrEqual(44);
    expect(b.left).toBeGreaterThanOrEqual(0);
    expect(b.right).toBeLessThanOrEqual(320);
    expect(b.textLeft).toBeGreaterThanOrEqual(b.left);
    expect(b.textRight).toBeLessThanOrEqual(b.right);
  }
});

test('Email in a list: "Write message" with a mailbox; without one it explains first', async ({ page, account }) => {
  const { company } = await data(account);
  await page.goto('/companies');
  await expect(page.locator('a[href^="mailto:"]')).toHaveCount(0);
  await row(page, 'Acme Roofing').getByRole('button', { name: /^Email / }).click();
  await expect(front(page, 'Write message')).toBeVisible();
  await page.keyboard.press('Escape');
  await page.goto('/people');
  await row(page, 'Ana Ruiz').getByRole('button', { name: 'Email Ana Ruiz' }).click();
  await expect(front(page, 'Write message')).toContainText('Ana Ruiz');
  await page.keyboard.press('Escape');
  await page.goto(`/companies/${company}`);
  await card(page, 'Contact details').getByRole('button', { name: 'office@acme.example' }).click();
  await expect(front(page, 'Write message')).toBeVisible();

  await account.send('DELETE', '/mailbox');
  await page.goto('/people');
  await row(page, 'Ana Ruiz').getByRole('button', { name: 'Email Ana Ruiz' }).click();
  const choice = front(page, 'Email Ana Ruiz');
  await expect(choice).toContainText('Connect your mailbox in Settings, or open this in your own email app.');
  await choice.getByRole('link', { name: 'Open in my email app' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-opened', 'mailto:ana@acme.example');
  await expect(front(page, 'What happened?')).toBeVisible();
  await page.keyboard.press('Escape');
  await row(page, 'Ana Ruiz').getByRole('button', { name: 'Email Ana Ruiz' }).click();
  await choice.getByRole('button', { name: 'Connect my mailbox' }).click();
  await expect(page).toHaveURL('/settings#emailAddress');
  await expect(card(page, 'Email').getByLabel(/^Email address/)).toBeFocused();
});

test('a click anywhere in a row opens it, except on its buttons', async ({ page, account }) => {
  const { company, person } = await data(account);
  for (const [url, name, id] of [['/companies', 'Acme Roofing', company], ['/people', 'Ana Ruiz', person]]) {
    await page.goto(url);
    const item = row(page, name);
    await expect(item).toBeVisible();
    const box = (await item.boundingBox())!;
    await page.mouse.click(box.x + box.width - 20, box.y + box.height / 2);
    await expect(page).toHaveURL(`${url}/${id}`);
    await page.goBack();
    await item.getByRole('button', { name: /^What happened with/ }).click();
    await expect(front(page, 'What happened?')).toBeVisible();
    await expect(page).toHaveURL(url);
  }
});

test('a new company asks who you talk to there; that person becomes the main contact', async ({ page, account }) => {
  void account;
  await page.goto('/companies');
  await page.getByRole('button', { name: 'New company' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('Company name').fill('Birch Bakery');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(front(page, 'Who do you talk to there?')).toBeVisible();
  await dialog.getByRole('textbox', { name: 'Name (required)' }).fill('Olga Reyes');
  await dialog.getByLabel('Email').fill('olga@birch.example');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('heading', { level: 1, name: 'Birch Bakery' })).toBeVisible();
  await expect(card(page, 'People')).toContainText('Olga Reyes');
  await expect(card(page, 'People').getByText('Main contact', { exact: true })).toBeVisible();
  await page.getByRole('button', { name: 'Add person' }).click();
  await expect(front(page, 'New person')).toContainText('Birch Bakery');
});

test('a postal address without a city, state or ZIP warns, and is saved all the same', async ({ page, account }) => {
  void account;
  await page.goto('/settings');
  const form = card(page, 'Account');
  await form.getByLabel('Postal address').fill('12 Main St');
  await expect(form).toContainText('no city, state or ZIP code');
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  await form.getByLabel('Postal address').fill('12 Main St\nMapleton, NC 28000');
  await expect(form).not.toContainText('seems to have no');
});
