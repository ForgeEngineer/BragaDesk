import { Page, expect, request } from '@playwright/test';
import { Account, isoDay } from './fixtures';
import { EXAMPLE_FILE, SHEETS_FILE, STRANGE_FILE, chooseFiles, matchStrange } from './lists';

interface Ids { company: string; blocked: string; person: string; deal: string; won: string }

/** Sample data that shows every state worth looking at. */
export async function fill(account: Account): Promise<Ids> {
  await account.importSamples();
  const company = await account.companyId('Stonebridge');
  const blocked = await account.companyId('Red Kite');
  const { items } = await account.get<{ items: { id: string }[] }>('/people?search=Oakshott');
  await account.post('/deals', { title: 'Estimate follow-up system', companyId: company, value: 4800, expiresOn: isoDay(9) });
  await account.post('/activities/with-follow-up', { type: 1, direction: 1, summary: 'Called, left a message', companyId: company, personId: items[0].id });
  await account.post('/activities', { type: 2, direction: 2, summary: 'Asked how long the setup takes. See https://stonebridgefence.example/estimates', companyId: company });
  await account.post('/tasks', { title: 'Send the quote', dueOn: isoDay(-1), companyId: company });
  await account.post('/tasks', { title: 'Renew business license', dueOn: isoDay(0) });
  await account.put(`/companies/${blocked}/do-not-contact`, { doNotContact: true });
  await account.put(`/companies/${await account.companyId('Juniper')}/status`, { status: 2 });
  const deals = async (title: string, more: object): Promise<string> => (await account.post('/deals', { title, companyId: company, ...more })).id;
  const deal = await deals('Truck lettering', { personId: items[0].id, stage: 4, value: 1250.5, expiresOn: isoDay(-2), expectedCloseOn: isoDay(20), proposalUrl: 'https://proposals.example/truck-lettering' });
  await account.post('/tasks', { title: 'Call about the quote', dueOn: isoDay(1), dealId: deal });
  await account.post('/activities', { type: 3, direction: 1, summary: 'Asked for two options', dealId: deal, companyId: company });
  await deals('Yard signs', { stage: 1 });
  const won = await deals('Website refresh', { stage: 3, value: 2400 });
  await account.post(`/deals/${won}/won`, {});
  const lost = await deals('Social media help', { value: 900 });
  await account.post(`/deals/${lost}/lost`, { reason: 'Chose a cousin who does it for free' });

  // Today, busy: one more of every reason.
  const other = async (name: string, more: object = {}): Promise<string> => (await account.post('/companies', { name, source: 2, phone: '704-555-0170', ...more })).id;
  const ago = (days: number): string => new Date(Date.now() - days * 86_400_000).toISOString();
  const replied = await other('Harbor Light Bakery', { email: 'hello@harborlight.example' });
  await account.post('/activities', { type: 2, direction: 1, summary: 'Sent the quote', companyId: replied, occurredUtc: ago(3) });
  await account.post('/activities', { type: 2, direction: 2, summary: 'Likes it, asked about dates', companyId: replied, occurredUtc: ago(1) });
  await account.post('/deals', { title: 'Order form', companyId: replied, stage: 4, value: 9200, expiresOn: isoDay(5) });
  const waiting = await other('Pinewood Cabinets', { email: 'shop@pinewood.example' });
  for (const days of [17, 8]) await account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: waiting, occurredUtc: ago(days) });
  const silent = await other('Copper Creek Heating and Air Conditioning Services');
  for (const days of [30, 20, 10]) await account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: silent, occurredUtc: ago(days) });
  const kickoff = await other('Willow Street Dental');
  const signed = await account.post('/deals', { title: 'Appointment reminders', companyId: kickoff, value: 3100 });
  await account.post(`/deals/${signed.id}/won`, {});
  await account.post('/deals', { title: 'Gift cards', companyId: await other('Oak & Ivy Florist'), stage: 2 });
  await account.post('/templates/starters', {});
  await account.useAi();
  await account.post('/people', { name: 'Mike Johnson', companyId: waiting, source: 7 });
  await account.post('/people', { name: 'Mike Stone', source: 7 });
  await account.post('/people', { name: 'Holly Baker', companyId: replied, source: 7 });
  return { company, blocked, person: items[0].id, deal, won };
}

export interface Screen {
  name: string;
  url: string;
  ready: string;
  /** Shown before any page can be: no title and no "?". */
  isBare?: true;
  /** Data to add first. */
  before?: () => Promise<unknown>;
  /** Opens what the screen is about, after the page loaded. */
  open?: (page: Page) => Promise<unknown>;
}

/** Types it on Today and reads it. */
const tell = (text: string, then: string) => async (page: Page): Promise<void> => {
  await page.getByRole('textbox', { name: 'What happened?' }).fill(text);
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByText(then).filter({ visible: true }).first()).toBeVisible();
};

const main = (page: Page) => page.getByRole('main');

export const screens = (ids: Ids): Screen[] => [
  { name: 'today', url: '/', ready: 'Send the quote' },
  { name: 'today-more-menu', url: '/', ready: 'Send the quote', open: (p) => p.getByRole('button', { name: /^More for/ }).nth(1).click() },
  { name: 'today-snooze', url: '/', ready: 'Send the quote', open: (p) => p.getByRole('button', { name: 'Snooze' }).first().click() },
  { name: 'color-menu', url: '/', ready: 'Send the quote', open: (p) => p.getByRole('button', { name: 'Colors and contrast' }).click() },
  { name: 'account-menu', url: '/', ready: 'Send the quote', open: (p) => p.getByRole('button', { name: 'Your account' }).click() },
  { name: 'companies', url: '/companies', ready: 'Blue Lantern Plumbing' },
  { name: 'companies-no-match', url: '/companies?q=nothing-like-this', ready: 'No companies match' },
  { name: 'people', url: '/people', ready: 'Tessa Quillfeather' },
  { name: 'company', url: `/companies/${ids.company}`, ready: 'Called, left a message' },
  { name: 'company-do-not-contact', url: `/companies/${ids.blocked}`, ready: 'Do not contact.' },
  { name: 'company-task-menu', url: `/companies/${ids.company}`, ready: 'Send the quote', open: (p) => p.getByRole('button', { name: 'More for: Send the quote' }).click() },
  { name: 'person', url: `/people/${ids.person}`, ready: 'Called, left a message' },
  { name: 'log-panel', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: (p) => main(p).getByRole('button', { name: 'What happened?' }).click() },
  { name: 'log-panel-blocked', url: `/companies/${ids.blocked}`, ready: 'Do not contact.', open: (p) => main(p).getByRole('button', { name: 'What happened?' }).click() },
  { name: 'log-panel-opt-out', url: `/people/${ids.person}`, ready: 'Called, left a message', open: async (p) => {
    await main(p).getByRole('button', { name: 'What happened?' }).click();
    await p.getByRole('dialog').getByRole('button', { name: 'Call', exact: true }).click();
    await p.getByRole('button', { name: 'They contacted me' }).click();
    await p.getByLabel('Asked not to be contacted').check();
  } },
  { name: 'capture-box', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: (p) => p.getByRole('button', { name: 'Write what happened' }).click() },
  { name: 'capture-review', url: '/', ready: 'Send the quote', open: tell('Talked to Holly Baker, wants the roof repair, quote by Friday, budget around $4,800. New number 704-555-0142', 'Roof repair, $4,800') },
  { name: 'capture-edit', url: '/', ready: 'Send the quote', open: async (p) => {
    await tell('Talked to Holly Baker, wants the roof repair, quote by Friday, budget around $4,800', 'Roof repair, $4,800')(p);
    await p.getByRole('button', { name: 'Edit what happened' }).click();
    await p.getByRole('button', { name: 'Edit deal' }).click();
  } },
  { name: 'capture-ask', url: '/', ready: 'Send the quote', open: tell('Talked to Mike, wants the roof repair, quote by soon', 'Which one?') },
  { name: 'capture-value-ask', url: '/', ready: 'Send the quote', open: async (p) => {
    await tell('Talked to Holly Baker, around $4,800 [ai forgets]', 'the deal value?')(p);
    await p.getByLabel('Is $4,800 the deal value?').check();
  } },
  { name: 'capture-value-change', url: '/', ready: 'Send the quote', open: tell('Talked to Holly Baker, budget went to $2,000', '→ $2,000') },
  { name: 'capture-new', url: '/', ready: 'Send the quote', open: tell('Email from Dana Fields at Bluebird Movers, stop emailing. dana@bluebird.example', 'Not on your list yet') },
  { name: 'capture-other', url: '/', ready: 'Send the quote', open: async (p) => {
    await tell('Called about the fence', "doesn't say who")(p);
    await p.getByLabel('Someone on my list').check();
  } },
  { name: 'capture-two-companies', url: '/', ready: 'Send the quote', open: tell('Talked to Ann at Acme, then talked to Joe at Beta', 'one at a time') },
  { name: 'capture-ai-failed', url: '/', ready: 'Send the quote', open: tell('Talked to Mike [ai down]', 'Here is the normal form') },
  { name: 'message-draft', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: async (p) => {
    await main(p).getByRole('button', { name: 'Write message' }).click();
    await p.getByLabel('Template').selectOption('First email');
    await p.getByRole('button', { name: 'Draft with AI' }).click();
    await expect(p.getByText('Here is a draft.')).toBeVisible();
  } },
  ...(['First email', 'LinkedIn first message'] as const).map((template) => ({
    name: template === 'First email' ? 'message-email' : 'message-linkedin', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: async (p: Page) => {
      await main(p).getByRole('button', { name: 'Write message' }).click();
      await p.getByLabel('Template').selectOption(template);
      await expect(p.getByLabel('Message', { exact: true })).toHaveValue(/^Hi /);
    } })),
  { name: 'observation-empty', url: `/companies/${ids.blocked}`, ready: 'Write what you noticed' },
  { name: 'template-form', url: '/settings', ready: '7-day follow-up', open: async (p) => {
    await p.getByRole('button', { name: 'Edit: First email' }).click();
    await p.getByLabel('Use exactly as written').scrollIntoViewIfNeeded();
  } },
  { name: 'company-form', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: (p) => p.getByRole('button', { name: 'Edit' }).click() },
  { name: 'person-form', url: '/people', ready: 'Tessa Quillfeather', open: (p) => p.getByRole('button', { name: 'New person' }).click() },
  { name: 'first-person', url: '/companies', ready: 'Blue Lantern Plumbing', open: async (p) => {
    await p.getByRole('button', { name: 'New company' }).click();
    await p.getByLabel('Company name').fill('Maple Street Books');
    await p.getByRole('button', { name: 'Save' }).click();
    await expect(p.getByRole('dialog', { name: 'Who do you talk to there?' })).toBeVisible();
  } },
  { name: 'email-choice', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: (p) => main(p).getByRole('button', { name: /^Email / }).first().click() },
  { name: 'close-question', url: '/people', ready: 'Tessa Quillfeather', open: async (p) => {
    await p.getByRole('button', { name: 'New person' }).click();
    await p.getByLabel('Job title').fill('Owner');
    await p.keyboard.press('Escape');
    await expect(p.getByRole('dialog', { name: 'Close without saving?' })).toBeVisible();
  } },
  { name: 'address-warning', url: '/settings', ready: 'Change password', open: async (p) => {
    await p.getByLabel('Postal address').fill('12 Main St');
    await p.getByText('This address seems to have no').scrollIntoViewIfNeeded();
  } },
  { name: 'confirm', url: `/companies/${ids.company}`, ready: 'Called, left a message', open: (p) => p.getByRole('button', { name: 'Delete company' }).click() },
  { name: 'companies-tags', url: '/companies?view=neverContacted&tag=maple%20county&tag=east', ready: 'maple county' },
  { name: 'deals', url: '/deals', ready: 'Estimate follow-up system' },
  { name: 'deals-proposal', url: '/deals?stage=4', ready: 'Truck lettering' },
  { name: 'deals-move', url: '/deals', ready: 'Estimate follow-up system', open: (p) => p.getByRole('button', { name: 'Move to: Estimate' }).click() },
  { name: 'deals-next-step', url: '/deals', ready: 'Estimate follow-up system', open: (p) => p.getByRole('button', { name: /^Add one.*Estimate/ }).click() },
  { name: 'deals-lost', url: '/deals?show=lost', ready: 'Chose a cousin' },
  { name: 'deal', url: `/deals/${ids.deal}`, ready: 'Asked for two options' },
  { name: 'deal-won', url: `/deals/${ids.won}`, ready: 'still listed as a lead' },
  { name: 'deal-form', url: `/deals/${ids.deal}`, ready: 'Asked for two options', open: (p) => p.getByRole('button', { name: 'Edit' }).click() },
  { name: 'deal-lost-form', url: `/deals/${ids.deal}`, ready: 'Asked for two options', open: (p) => p.getByRole('button', { name: 'Mark lost' }).click() },
  { name: 'activity', url: '/activity', ready: 'Asked for two options' },
  { name: 'activity-imported', url: '/activity?imported=true&type=4', ready: 'from the import' },
  { name: 'settings', url: '/settings', ready: 'Change password' },
  { name: 'missing-page', url: '/nowhere', ready: "This page doesn't exist" },
];

/** For Sam, with Ana in the same account: everything that says who. In this order: each adds to the one before. */
export const teamScreens = (sam: Account, ana: Account): Screen[] => {
  const ids = { company: '', person: '', deal: '' };
  const at = (name: string, page: 'companies' | 'people' | 'deals', ready: string, open?: (p: Page) => Promise<unknown>): Screen => ({
    name, url: `/${page}`, ready: { companies: 'New company', people: 'New person', deals: 'New deal' }[page], open: async (p) => {
      await p.goto(`/${page}/${page === 'companies' ? ids.company : page === 'people' ? ids.person : ids.deal}`);
      await expect(p.getByText(ready).filter({ visible: true }).first()).toBeVisible();
      await open?.(p);
    },
  });
  const write = (p: Page): Promise<void> => main(p).getByRole('button', { name: 'Write message' }).click();
  const asked = (p: Page) => expect(p.getByText('Contact them anyway?')).toBeVisible();
  return [
    { name: 'team-today-mine', url: '/', ready: 'Everybody', before: async () => {
      await sam.importSamples();
      ids.company = await sam.companyId('Stonebridge');
      ids.person = (await sam.get<{ items: { id: string }[] }>('/people?search=Oakshott')).items[0].id;
      ids.deal = (await sam.post('/deals', { title: 'Truck lettering', companyId: ids.company, personId: ids.person, stage: 4, value: 1250.5, expiresOn: isoDay(-2) })).id;
      await ana.post('/activities', { type: 1, direction: 1, summary: 'Called, left a message', companyId: ids.company, personId: ids.person });
      await sam.post('/activities', { type: 4, direction: 3, summary: 'Closed on Mondays', companyId: ids.company });
      const mine = (await sam.post('/companies', { name: 'Harbor Light Bakery', source: 2, phone: '704-555-0170', email: 'hello@harborlight.example' })).id;
      await sam.post('/activities', { type: 2, direction: 1, summary: 'Sent the quote', companyId: mine, occurredUtc: new Date(Date.now() - 3 * 86_400_000).toISOString() });
      await sam.post('/activities', { type: 2, direction: 2, summary: 'Likes it, asked about dates', companyId: mine });
      await sam.post('/people', { name: 'Holly Baker', companyId: mine, source: 7 });
      await sam.post('/tasks', { title: 'Order the new sign', dueOn: isoDay(0), companyId: mine, assignedToUserId: ana.userId });
      await sam.post('/tasks', { title: 'Renew business license', dueOn: isoDay(0) });
      await ana.post('/tasks', { title: 'Send the photos', dueOn: isoDay(-1), companyId: ids.company, assignedToUserId: sam.userId });
      await sam.post('/templates/starters', {});
      await sam.useAi();
    } },
    { name: 'team-today-everybody', url: '/', ready: 'for Ana', before: () => sam.put('/today/view', { everybody: true }) },
    { name: 'team-companies', url: '/companies', ready: 'In charge: Ana' },
    { name: 'team-companies-mine', url: '/companies?inCharge=me', ready: 'In charge: you' },
    { name: 'team-companies-no-match', url: '/companies?inCharge=me&q=nothing-like-this', ready: 'No companies match' },
    { name: 'team-hint', url: '/companies', ready: 'In charge: Ana', open: async (p) => {
      await main(p).getByRole('button', { name: 'Explain: In charge' }).click();
      await expect(p.getByRole('note')).toContainText('takes care of this customer');
    } },
    { name: 'team-people', url: '/people', ready: 'In charge: Ana' },
    at('team-company', 'companies', 'Ana called'),
    at('team-person', 'people', 'Ana called'),
    at('team-deal', 'deals', 'In charge: Ana'),
    { name: 'team-deals', url: '/deals?stage=4', ready: 'In charge: Ana' },
    { name: 'team-deals-lost', url: '/deals?show=lost&inCharge=nobody', ready: 'Nothing matches.' },
    { name: 'team-activity', url: '/activity?imported=true', ready: 'Import' },
    at('team-question', 'companies', 'Ana called', async (p) => {
      await write(p);
      await asked(p);
    }),
    at('team-change-task', 'companies', 'Ana called', async (p) => {
      await p.getByRole('button', { name: 'More for: Send the photos' }).click();
      await p.getByRole('button', { name: 'Change name, date or who does it' }).click();
      await expect(p.getByLabel('Who does it')).toBeVisible();
    }),
    at('team-new-task', 'companies', 'Ana called', (p) => p.getByLabel('New task').fill('Send the quote')),
    { name: 'team-add-task', url: '/', ready: 'for Ana', open: (p) => p.getByRole('button', { name: 'Add a task' }).click() },
    { name: 'team-capture', url: '/', ready: 'for Ana', open: async (p) => {
      await tell('Talked to Holly Baker, Ana will send the quote by Friday', 'Your text names Ana')(p);
      await p.getByRole('button', { name: 'Looks right' }).click();
      await expect(p.getByText('Choose who does this.').first()).toBeVisible();
    } },
    { name: 'team-help', url: '/help/team', ready: 'Working as a team' },
    { name: 'team-help-panel', url: '/companies', ready: 'In charge: Ana', open: async (p) => {
      await p.getByRole('button', { name: 'Help with this page' }).click();
      await expect(p.getByText('whose companies you want to see')).toBeVisible();
    } },
    { name: 'team-page', url: '/team', ready: 'Open invites', before: async () => {
      for (const email of ['old@invited.example', 'a-very-long-name-that-takes-much-room@invited.example']) await sam.invite(email);
      await sam.linksGetTooOld();
      await sam.invite('new@invited.example', 'Owner');
      await sam.post(`/team/members/${ana.userId}/reset-link`, {});
      const rosa = await sam.join(await request.newContext({ baseURL: process.env['BD_E2E_ORIGIN'], ignoreHTTPSErrors: true }), 'Rosa');
      await sam.send('POST', `/team/members/${rosa.userId}/remove`, {});
    } },
    { name: 'team-page-work-hint', url: '/team', ready: 'Latest from the team', open: async (p) => {
      await p.getByRole('button', { name: 'Explain: What the team is doing' }).click();
      await expect(p.getByRole('note')).toContainText('not to do the same work twice');
    } },
    { name: 'team-tasks', url: '/team', ready: 'Latest from the team', open: async (p) => {
      await p.getByRole('link', { name: /^2 open tasks.*: Sam$|^1 open task.*: Sam$/ }).click();
      await expect(p.getByText('Send the photos')).toBeVisible();
    } },
    { name: 'team-tasks-empty', url: '/team/00000000-0000-7000-8000-000000000000/tasks', ready: 'This person is not on your team.' },
    { name: 'team-page-change', url: '/team', ready: 'Open invites', open: (p) => p.getByRole('button', { name: 'Change: Ana' }).click() },
    { name: 'team-page-role', url: '/team', ready: 'Open invites', open: async (p) => {
      await p.getByRole('button', { name: 'Change: Ana' }).click();
      await p.getByRole('button', { name: 'Make a manager' }).click();
    } },
    { name: 'team-page-hint', url: '/team', ready: 'Open invites', open: async (p) => {
      await p.getByRole('button', { name: 'Explain: Manager and Member' }).click();
      await expect(p.getByRole('note')).toContainText('at least one');
    } },
    { name: 'team-invite', url: '/team', ready: 'Open invites', open: async (p) => {
      await p.getByRole('button', { name: 'Invite somebody' }).click();
      await p.getByRole('button', { name: 'Make the link' }).click();
      await expect(p.getByText('Write their email.')).toBeVisible();
    } },
    { name: 'team-link', url: '/team', ready: 'Open invites', open: async (p) => {
      await p.getByRole('button', { name: 'New link: old@invited.example' }).click();
      await expect(p.getByRole('dialog', { name: 'Give them this link' })).toBeVisible();
    } },
    { name: 'team-remove', url: '/team', ready: 'Open invites', open: async (p) => {
      await p.getByRole('button', { name: 'Change: Ana' }).click();
      await p.getByRole('button', { name: 'Remove from the team' }).click();
      await p.getByRole('dialog').getByRole('button', { name: 'Remove from the team' }).click();
      await expect(p.getByText('Choose who gets them.')).toBeVisible();
    } },
    { name: 'team-settings', url: '/settings', ready: 'Change password', open: (p) => p.getByRole('link', { name: 'Open Team' }).scrollIntoViewIfNeeded() },
    { name: 'team-link-signed-in', url: '/join#something', ready: 'Somebody is signed in here already.' },
  ];
};

/** What a member sees, in Ana's own browser, from the first moment. In this order. */
export const memberScreens = (sam: Account, ana: Account): Screen[] => {
  const card = (n: number) => async (p: Page): Promise<void> => {
    for (let i = 1; i < n; i++) await p.getByRole('button', { name: 'Next' }).click();
    await expect(p.getByText(`${n} of 4`)).toBeVisible();
    await expect.poll(() => p.locator('bd-introduction img').evaluate((i: HTMLImageElement) => i.complete && i.naturalWidth > 0)).toBe(true);
  };
  let company = '';
  return [
    ...[1, 2, 3, 4].map((n) => ({ name: `member-introduction-${n}`, url: '/', ready: '1 of 4', open: card(n) })),
    { name: 'member-getting-started', url: '/', ready: '0 of 4 done', before: () => ana.notNew([1]) },
    { name: 'member-team', url: '/team', ready: 'Latest from the team' },
    { name: 'member-settings', url: '/settings', ready: 'Only a manager can change these.' },
    { name: 'member-import', url: '/companies/import', ready: 'Only a manager can import a list.' },
    { name: 'member-companies-empty', url: '/companies', ready: 'Add your first company' },
    { name: 'member-company', url: '/companies', ready: 'Cobblewick', before: async () => {
      company = (await ana.post('/companies', { name: 'Cobblewick', source: 7, email: 'office@cobblewick.example' })).id;
      await ana.post('/activities', { type: 1, direction: 1, summary: 'Left a message', companyId: company });
      await sam.post('/activities', { type: 4, direction: 3, summary: 'Closed on Mondays', companyId: company });
      await sam.post('/tasks', { title: 'Send the quote', companyId: company, assignedToUserId: ana.userId });
      await sam.post('/templates/starters', {});
    }, open: async (p) => {
      await p.getByRole('link', { name: 'Cobblewick', exact: true }).click();
      await expect(p.getByText('Closed on Mondays').filter({ visible: true }).first()).toBeVisible();
    } },
    { name: 'member-message', url: '/companies', ready: 'Cobblewick', open: async (p) => {
      await p.goto(`/companies/${company}`);
      await main(p).getByRole('button', { name: 'Write message' }).click();
      await p.getByLabel('Template').selectOption('First email');
      await expect(p.getByText('ask a manager to write it in Settings').first()).toBeVisible();
    } },
  ];
};

/** The pages behind a link, for somebody who is not signed in. */
export const linkScreens = (sam: Account, ana: Account): Screen[] => {
  let url = '';
  const at = (name: string, ready: string, before: () => Promise<string>, open?: Screen['open']): Screen => ({
    name, ready, open, get url() { return url; }, before: async () => { url = await before(); },
  });
  return [
    at('join', 'invited you to work at', async () => `/join#${await sam.invite('new@invited.example')}`),
    at('join-errors', 'invited you to work at', async () => url, (p) => p.getByRole('button', { name: 'Join', exact: true }).click()),
    at('reset', 'Your old password stops working', async () => `/reset#${(await sam.post<{ token: string }>(`/team/members/${ana.userId}/reset-link`, {})).token}`),
    at('join-not-valid', "This link doesn't work.", async () => '/join#invented'),
    at('join-email-taken', 'one email belongs to one business', async () => {
      const elsewhere = await new Account(await request.newContext({ baseURL: process.env['BD_E2E_ORIGIN'], ignoreHTTPSErrors: true })).register('Rosa', 'Other Co');
      return `/join#${await sam.invite(elsewhere.email)}`;
    }),
    at('reset-not-valid', "This link doesn't work.", async () => '/reset#invented'),
    at('join-help', 'invited you to work at', async () => `/join#${await sam.invite('another@invited.example')}`, async (p) => {
      await p.getByRole('button', { name: 'Help with this page' }).click();
      await expect(p.getByRole('heading', { name: 'What this is for' })).toBeVisible();
    }),
  ];
};
/** Opening a link that doesn't work. */
export const NOT_VALID = /\/auth\/(invite|reset)\/open$/;

/** For an account with nothing in it. In this order: each adds to the one before. */
export const quietScreens = (account: Account): Screen[] => [
  { name: 'today-empty', url: '/', ready: "You're all caught up" },
  { name: 'message-starters', url: '/companies', ready: 'Quiet Company', before: () => account.post('/companies', { name: 'Quiet Company', source: 7 }), open: async (p) => {
    await p.getByRole('link', { name: 'Quiet Company' }).click();
    await main(p).getByRole('button', { name: 'Write message' }).click();
    await expect(p.getByRole('button', { name: 'Add starter templates' })).toBeVisible();
  } },
  { name: 'team-alone', url: '/team', ready: 'You work here alone now.' },
  { name: 'settings-no-templates', url: '/settings', ready: 'Add starter templates' },
  { name: 'today-caught-up', url: '/', ready: 'Not a fit', before: () => account.importSamples() },
  { name: 'today-one-item', url: '/', ready: 'contacted you today', before: async () => {
    await account.post('/activities', { type: 1, direction: 2, summary: 'Asked for a price', companyId: await account.companyId('Stonebridge') });
  } },
  { name: 'today-done-for-today', url: '/', ready: 'Done for today.', before: async () => {
    const { newContacts } = await account.get<{ newContacts: { companies: { id: string }[] } }>('/today');
    for (const c of newContacts.companies) await account.post('/activities', { type: 1, direction: 1, summary: 'Called', companyId: c.id });
  } },
];

/** For an account that has never seen the app: the introduction, the first steps, the help and the empty pages. In this order. */
export const helpScreens = (account: Account): Screen[] => {
  const card = (n: number) => async (p: Page): Promise<void> => {
    for (let i = 1; i < n; i++) await p.getByRole('button', { name: 'Next' }).click();
    await expect(p.getByText(`${n} of 5`)).toBeVisible();
    await expect.poll(() => p.locator('bd-introduction img').evaluate((i: HTMLImageElement) => i.complete && i.naturalWidth > 0)).toBe(true);
  };
  const explain = (word: string) => async (p: Page): Promise<void> => {
    const front = (await p.getByRole('dialog').count()) ? p.getByRole('dialog') : p.getByRole('main');
    await front.getByRole('button', { name: `Explain: ${word}` }).first().click();
    await expect(p.getByRole('note')).toBeVisible();
  };
  return [
    ...[1, 2, 3, 4, 5].map((n) => ({ name: `introduction-${n}`, url: '/', ready: '1 of 5', open: card(n) })),
    { name: 'getting-started', url: '/', ready: '0 of 5 done', before: () => account.notNew([1]) },
    { name: 'help-panel', url: '/', ready: '0 of 5 done', open: async (p) => {
      await p.getByRole('button', { name: 'Help with this page' }).click();
      await expect(p.getByRole('heading', { name: 'What this is for' })).toBeVisible();
    } },
    { name: 'help-panel-topics', url: '/deals', ready: 'No deals yet.', open: async (p) => {
      await p.getByRole('button', { name: 'Help with this page' }).click();
      await p.getByRole('button', { name: 'All help topics' }).click();
      await expect(p.getByRole('button', { name: 'Your first day' })).toBeVisible();
    } },
    { name: 'companies-empty', url: '/companies', ready: 'New company' },
    { name: 'people-empty', url: '/people', ready: 'New person' },
    { name: 'deals-lost-empty', url: '/deals?show=lost', ready: 'No lost deals.' },
    { name: 'activity-empty', url: '/activity', ready: 'Your mailbox is not connected' },
    { name: 'add-task', url: '/', ready: '0 of 5 done', open: (p) => p.getByRole('button', { name: 'Add a task' }).click() },
    { name: 'log-add-company', url: '/people', ready: 'New person', open: async (p) => {
      await p.goto('/');
      await p.getByRole('textbox', { name: 'What happened?' }).fill('Talked about shelves');
      await p.getByRole('main').getByRole('button', { name: 'Continue' }).click();
      await p.getByRole('dialog').getByRole('button', { name: 'Add a company' }).click();
      await expect(p.getByRole('dialog', { name: 'New company' })).toBeVisible();
    } },
    { name: 'log-no-type', url: '/', ready: '1 of 5 done', before: () => account.post('/companies', { name: 'Test Company', source: 7 }), open: async (p) => {
      await p.getByRole('main').getByRole('button', { name: 'Continue' }).click();
      await p.getByRole('dialog').getByLabel('Company', { exact: true }).fill('Test');
      await p.getByRole('button', { name: /^Test Company/ }).click();
      await p.getByRole('dialog').getByRole('button', { name: 'Save', exact: true }).click();
      await expect(p.getByText('Choose Note if you')).toBeVisible();
    } },
    { name: 'saved-to', url: '/', ready: '1 of 5 done', open: async (p) => {
      await p.getByRole('main').getByRole('button', { name: 'Continue' }).click();
      await p.getByLabel('Company', { exact: true }).fill('Test');
      await p.getByRole('button', { name: /^Test Company/ }).click();
      await p.getByRole('button', { name: 'Call', exact: true }).last().click();
      await p.getByRole('dialog').getByRole('button', { name: 'Save', exact: true }).click();
      await expect(p.getByText('Saved to Test Company')).toBeVisible();
    } },
    { name: 'check-line', url: '/', ready: 'Last checked just now', before: async () => { await account.useMailbox(); await account.post('/mailbox/check', {}); } },
    { name: 'hint', url: '/companies', ready: 'Test Company', open: explain('Waiting on reply') },
    { name: 'hint-settings', url: '/settings', ready: 'Change password', open: explain('Focus tags') },
    { name: 'hint-in-window', url: '/companies', ready: 'Test Company', open: async (p) => {
      await p.getByRole('link', { name: 'Test Company' }).click();
      await p.getByRole('main').getByRole('button', { name: 'Write message' }).click();
      await p.getByRole('dialog').getByRole('button', { name: 'Add starter templates' }).click();
      await p.getByLabel('Template').selectOption('First email');
      await explain('What did you notice')(p);
    } },
    { name: 'help-over-window', url: '/deals', ready: 'New deal', open: async (p) => {
      await p.getByRole('button', { name: 'New deal' }).first().click();
      await p.getByRole('button', { name: 'Help with this window' }).click();
      await expect(p.getByRole('heading', { name: 'What this is for' })).toBeVisible();
    } },
    { name: 'help', url: '/help', ready: 'Your first day' },
    { name: 'help-search', url: '/help', ready: 'Your first day', open: async (p) => {
      await p.getByRole('searchbox').fill('reminder');
      await expect(p.getByText('Words explained')).toHaveCount(0);
    } },
    { name: 'help-search-none', url: '/help', ready: 'Your first day', open: (p) => p.getByRole('searchbox').fill('zebra') },
    ...['first-day', 'importing', 'settings', 'words', 'not-working'].map((t) => ({ name: `help-${t}`, url: `/help/${t}`, ready: 'All help topics', open: (p: Page) => expect(p.getByRole('heading', { level: 1 })).toBeVisible() })),
    { name: 'help-no-topic', url: '/help/nothing', ready: 'There is no such help topic' },
  ];
};

/** Nobody can wait 60 days here, so the real answer is changed on its way to the page: the day it was written. */
export const oldObservation = (page: Page): Promise<unknown> =>
  page.route(/\/api\/v1\/messages\/context/, async (route) => {
    const response = await route.fetch();
    const context = await response.json();
    Object.assign(context.observation, { writtenUtc: '2026-01-05T15:00:00Z', isOld: true, oldNote: 'You wrote this on Jan 5.' });
    await route.fulfill({ response, json: context });
  });

/** For an account of its own, with a mailbox: every state of sending an email. In this order: each adds to the one before. */
export const emailScreens = (account: Account): Screen[] => {
  const ids = { company: '', person: '' };
  const main = (p: Page) => p.getByRole('main');
  const settings = (p: Page) => p.getByRole('region', { name: 'Email', exact: true });
  const panel = (p: Page) => p.getByRole('dialog', { name: 'Write message' });
  const mailbox = (more: object = {}) => (): Promise<void> => account.useMailbox(more);
  const test = (then: string) => async (p: Page): Promise<void> => {
    await settings(p).getByRole('button', { name: 'Test connection' }).click();
    await expect(settings(p).getByRole('list', { name: 'Result of the test' })).toContainText(then);
    await settings(p).scrollIntoViewIfNeeded();
  };
  const write = async (p: Page, body: string): Promise<void> => {
    await main(p).getByRole('button', { name: 'Write message' }).click();
    await panel(p).getByLabel('Template').selectOption('First email');
    await expect(panel(p).getByRole('region', { name: 'What will be sent' })).toBeVisible();
    await panel(p).getByLabel('Message', { exact: true }).fill(body);
  };
  const first = async (p: Page): Promise<void> => {
    await main(p).getByRole('button', { name: 'Write message' }).click();
    await panel(p).getByLabel('Template').selectOption('First email');
    await expect(panel(p).getByRole('region', { name: 'What will be sent' })).toBeVisible();
  };
  const observe = (text: string): Promise<unknown> => account.put(`/companies/${ids.company}/observation`, { text });
  const press = (p: Page): Promise<void> => panel(p).getByRole('button', { name: 'Send', exact: true }).click();
  const email = (body: string): Promise<unknown> => account.post('/emails', {
    key: crypto.randomUUID(), companyId: ids.company, personId: ids.person, to: 'odette@acme.example', subject: 'A question about Acme & Sons', body,
    includeFooter: true, followUp: true, evenIfRecent: true,
  });
  /** Its address is only known once it exists. */
  const company = (name: string, open: (p: Page) => Promise<unknown>, before?: () => Promise<unknown>): Screen =>
    ({ name, url: '/companies', ready: 'Acme & Sons', before, open: async (p) => {
      await p.getByRole('link', { name: 'Acme & Sons' }).click();
      await expect(p.getByRole('heading', { level: 1, name: 'Acme & Sons' })).toBeVisible();
      await open(p);
    } });
  return [
    { name: 'email-not-connected', url: '/settings', ready: 'Not connected.', before: async () => {
      ids.company = (await account.post('/companies', { name: 'Acme & Sons', source: 7 })).id;
      ids.person = (await account.post('/people', { name: 'Odette Díaz', companyId: ids.company, email: 'odette@acme.example', source: 7 })).id;
      await account.put(`/companies/${ids.company}/primary-contact`, { personId: ids.person });
      await account.post('/templates/starters', {});
    }, open: async (p) => {
      await settings(p).getByLabel(/^Email address/).fill('made-up@gmail.com');
      await settings(p).getByRole('button', { name: 'Suggest servers' }).click();
      await expect(settings(p).getByLabel(/^Outgoing server/)).toHaveValue('smtp.gmail.com');
      await settings(p).getByRole('button', { name: 'Save and test' }).click();
      await expect(settings(p)).toContainText('Write the password.');
    } },
    { name: 'email-connected', url: '/settings', ready: 'Connected as', before: mailbox(), open: test('works') },
    { name: 'email-test-failed', url: '/settings', ready: 'Connected as', before: mailbox({ password: 'wrong password' }), open: test('does not work') },
    { name: 'email-test-no-incoming', url: '/settings', ready: 'Connected as', before: mailbox({ imapHost: 'closed.example.com' }), open: test('does not work') },
    company('email-compose', (p) => write(p, 'Hi Odette,\n\nWould you have 10 minutes this week?'), mailbox()),
    company('email-failed', async (p) => {
      await write(p, 'Hi Odette, one question. [mail refused]');
      await press(p);
      await expect(panel(p).getByRole('alert')).toContainText('Not sent.');
    }),
    company('email-in-timeline', async (p) => {
      await main(p).getByRole('button', { name: 'Show message' }).click();
      await expect(main(p)).toContainText('Would you have 10 minutes');
    }, () => email('Hi Odette,\n\nWould you have 10 minutes this week?')),
    { name: 'email-unknown', url: '/', ready: 'Was this email sent?', before: () => email(`Hi Odette. [mail lost] ${crypto.randomUUID()}`) },
    company('email-limit', async (p) => {
      await write(p, 'Hi Odette, one more thing.');
      await expect(panel(p)).toContainText('You reached your limit');
    }, mailbox({ dailyLimit: 1 })),
    company('email-after-reply', (p) => write(p, 'Hi Odette, here it is.'), async () => {
      await mailbox()();
      await account.post('/activities', { type: 2, direction: 2, summary: 'Asked for a price', companyId: ids.company, personId: ids.person });
    }),
    { name: 'template-own-footer', url: '/settings', ready: 'You can delete them here.', before: () => account.post('/templates', {
      name: 'An older email', channel: 1, subject: 'Hello', body: 'Hi {FirstName},\n\nHow are you?\n\n12 Main St\nMapleton, NC 28000',
    }), open: (p) => p.getByText('You can delete them here.').scrollIntoViewIfNeeded() },
    company('message-missing', async (p) => {
      await first(p);
      await expect(panel(p).getByText('Before this can go out, it needs:')).toBeVisible();
      await panel(p).getByRole('link', { name: 'Your postal address' }).scrollIntoViewIfNeeded();
    }, async () => {
      await mailbox()();
      await account.useProfile({ whatWeDo: '', postalAddress: '' });
    }),
    company('observation-edit', (p) => main(p).getByRole('button', { name: 'Write what you noticed' }).click()),
    company('observation-unused', (p) => expect(main(p)).toContainText('Not used in a message yet.'), () => observe('Your new sign is easy to read from the road.')),
    company('message-first', async (p) => {
      await first(p);
      await expect(panel(p).getByRole('region', { name: 'What will be sent' })).toContainText('Your new sign');
      if (await panel(p).getByLabel('Add my address and the opt-out sentence').isVisible()) await panel(p).getByLabel('Add my address and the opt-out sentence').check();
      await panel(p).getByRole('region', { name: 'The app adds this under your message' }).scrollIntoViewIfNeeded();
    }, () => account.useProfile()),
    company('message-old-observation', async (p) => {
      await oldObservation(p);
      await first(p);
      await expect(panel(p).getByLabel('Still true')).toBeVisible();
      await p.unrouteAll();
      await panel(p).getByLabel('Still true').scrollIntoViewIfNeeded();
    }),
    company('observation-used', (p) => expect(main(p)).toContainText('You used this on'), () => email('Hi Odette. Your new sign is easy to read from the road.')),
    company('message-used-observation', async (p) => {
      await first(p);
      await expect(panel(p)).toContainText('You used this on');
      await panel(p).getByText('You used this on').scrollIntoViewIfNeeded();
    }),
    company('message-as-written', async (p) => {
      await main(p).getByRole('button', { name: 'Write message' }).click();
      await panel(p).getByLabel('Template').selectOption('My own words');
      await expect(panel(p)).toContainText('used exactly as written');
    }, () => account.post('/templates', { name: 'My own words', channel: 1, subject: 'Hello', body: 'Hi {FirstName},\n\nHow are you?', useAsWritten: true })),
    company('message-words', async (p) => {
      await write(p, 'Hi Odette, are you the developer?');
      await panel(p).getByRole('button', { name: 'Open in my email app' }).click();
      await expect(p.getByRole('dialog', { name: /This message says/ })).toBeVisible();
    }, () => account.useProfile({ neverUseWords: ['developer'] })),
    // Last: the message stays in the tab until its question is answered, so the next page would open it again.
    { name: 'email-recent', url: '/', ready: 'Good', open: async (p) => {
      await p.goto(`/companies/${ids.company}`);
      await write(p, 'Hi Odette, one more thing.');
      await press(p);
      await expect(p.getByRole('dialog', { name: /^You emailed/ })).toBeVisible();
    } },
  ];
};

/** For an account of its own: every state of reading replies. In this order: each adds to the one before. */
export const replyScreens = (account: Account): Screen[] => {
  const ids = { company: '', person: '' };
  const comes = (back: string) => async (): Promise<void> => {
    await account.post('/emails', {
      key: crypto.randomUUID(), companyId: ids.company, personId: ids.person, to: 'odette@cobblewick.example', subject: 'A question about your website',
      body: `Hi Odette,\n\nCan people book online?\n\n${back}`, includeFooter: true, followUp: true, evenIfRecent: true,
    });
    await account.post('/mailbox/check', {});
  };
  const read = (name: string, back: string, shown: string, more?: (p: Page) => Promise<unknown>): Screen =>
    ({ name, url: '/activity', ready: 'New messages', before: comes(back), open: async (p) => {
      await p.getByRole('button', { name: /^Open: / }).first().click();
      await expect(p.getByRole('dialog')).toContainText(shown);
      await more?.(p);
    } });
  return [
    { name: 'reply-settings', url: '/settings', ready: 'Not checked yet.', before: async () => {
      ids.company = (await account.post('/companies', { name: 'Cobblewick', source: 7 })).id;
      ids.person = (await account.post('/people', { name: 'Odette Díaz', companyId: ids.company, email: 'odette@cobblewick.example', source: 7 })).id;
      await account.useMailbox();
    }, open: (p) => p.getByRole('button', { name: 'Check now' }).scrollIntoViewIfNeeded() },
    { name: 'reply-today', url: '/', ready: 'replied', before: comes('[mail reply: Yes, we would love that. Our booking page never worked well, and people call us at all hours. The plan is attached.]') },
    { name: 'reply-news', url: '/activity', ready: 'New messages' },
    { name: 'reply-notice', url: '/deals', ready: 'Deals', open: async (p) => {
      await p.waitForLoadState('networkidle');
      await comes('[mail reply: One more thing: can we start in January?]')();
      await expect(p.locator('bd-toasts')).toContainText('replied', { timeout: 20_000 });
    } },
    read('reply-window', '[mail reply: The plan is attached. When can you start?]', 'floor-plan.pdf', (p) => p.getByRole('button', { name: 'Show earlier messages' }).click()),
    read('reply-other-address', '[mail other: Odette left. Write to me instead.]', 'Add this person?'),
    read('reply-unclear-no', '[mail reply: No thanks, but call me in March]', 'Do they want you to stop writing?'),
    { name: 'reply-answer', url: '/activity', ready: 'New messages', before: comes('[mail reply: Tuesday works for us.]'), open: async (p) => {
      await p.getByRole('button', { name: /^Open: / }).first().click();
      await p.getByRole('dialog').getByRole('button', { name: 'Reply', exact: true }).click();
      const panel = p.getByRole('dialog', { name: 'Write message' });
      await panel.getByLabel('Message', { exact: true }).fill('Great, talk on Tuesday.');
      await expect(panel.getByRole('region', { name: 'What will be sent' })).toContainText('Great, talk');
    } },
    read('reply-bounce', '[mail bounce]', "This address doesn't work"),
    { name: 'reply-person-fails', url: '/people', ready: 'Odette Díaz', open: async (p) => {
      await p.getByRole('link', { name: 'Odette Díaz' }).click();
      await expect(p.getByText("This address doesn't work")).toBeVisible();
    } },
    { name: 'reply-timeline', url: '/activity', ready: 'Automatic reply', before: comes('[mail automatic: I am away until January 4]') },
    read('reply-no-thanks', '[mail reply: No thanks]', 'marked Do not contact'),
    { name: 'reply-check-failed', url: '/settings', ready: "The last check didn't work.", before: async () => {
      await account.useMailbox({ imapHost: 'closed.example.com' });
      await account.post('/mailbox/check', {});
    }, open: (p) => p.getByRole('button', { name: 'Check now' }).scrollIntoViewIfNeeded() },
  ];
};

/** For an account of its own: "No reply needed", on Today, in the window and in the history. In this order. */
export const noReplyScreens = (account: Account): Screen[] => {
  const ids = { company: '', person: '' };
  const said = 'Cobblewick & Daughters Garden Furniture';
  return [
    { name: 'no-reply-hint', url: '/', ready: 'replied', before: async () => {
      ids.company = (await account.post('/companies', { name: said, source: 7, phone: '704-555-0100' })).id;
      ids.person = (await account.post('/people', { name: 'Odette Díaz', companyId: ids.company, email: 'odette@cobblewick.example', phone: '704-555-0101', source: 7 })).id;
      const other = (await account.post('/companies', { name: 'Birch Roofing', source: 7, phone: '704-555-0102' })).id;
      await account.post('/activities', { type: 1, direction: 2, summary: 'Asked for a price', companyId: other, occurredUtc: new Date(Date.now() - 86_400_000).toISOString() });
      await account.useMailbox();
      await account.post('/emails', {
        key: crypto.randomUUID(), companyId: ids.company, personId: ids.person, to: 'odette@cobblewick.example', subject: 'Your bench',
        body: 'Hi Odette. [mail reply: Thanks, all clear.]', includeFooter: true, followUp: true, evenIfRecent: true,
      });
      await account.post('/mailbox/check', {});
    }, open: (p) => p.getByRole('button', { name: 'Explain: No reply needed' }).click() },
    { name: 'no-reply-window', url: '/', ready: 'Thanks, all clear.', open: async (p) => {
      await p.getByRole('button', { name: `Read the message: ${said}` }).click();
      const window = p.getByRole('dialog');
      await window.getByRole('button', { name: 'No reply needed' }).click();
      await expect(window.getByRole('button', { name: 'Undo' })).toBeEnabled();
    } },
    { name: 'no-reply-timeline', url: '/activity', ready: 'No reply needed' },
    { name: 'no-reply-said', url: '/', ready: 'Birch Roofing', open: async (p) => {
      await p.getByRole('button', { name: 'No reply needed: Birch Roofing' }).click();
      await expect(p.locator('bd-toasts').getByRole('button', { name: 'Add a task' })).toBeVisible();
    } },
  ];
};

/** Companies near and far, for the order "Nearest first". The cities are real, everything else is invented. */
export async function nearAndFar(account: Account): Promise<{ near: string }> {
  const add = async (name: string, more: object = {}): Promise<string> => (await account.post('/companies', { name, source: 7, phone: '704-555-0100', ...more })).id;
  await add('Amber Mill Works', { city: 'Raleigh', state: 'North Carolina' });
  await add('Bluebird Movers', { city: 'Anywhere', state: 'NC' });
  const near = await add('Cobblewick', { city: 'Mt Holly', state: 'nc' });
  await add('Dovetail Studio');
  await add('Elm Street Framing', { zipCode: '28001' });
  await account.post('/people', { name: 'Odette Díaz', companyId: near, source: 7 });
  await account.post('/people', { name: 'Ada Nowhere', source: 7 });
  return { near };
}

/** The first page of an account with a place to start from. */
export const startFrom = async (account: Account, more: object = {}): Promise<unknown> =>
  account.put('/account/settings', { ...(await account.get<object>('/account/settings')), startingPlace: 'Charlotte, NC', ...more });

/** "Nearest first" and "Check mail", in every state. In this order: each adds to the one before. */
export const nearestScreens = (account: Account): Screen[] => {
  let near = '';
  const press = (then: string) => async (p: Page): Promise<void> => {
    await p.getByRole('button', { name: 'Check mail' }).click();
    await expect(p.locator('bd-toasts')).toContainText(then);
  };
  const list: Screen[] = [
    { name: 'nearest-no-start', url: '/companies?sort=nearest', ready: 'Where do you start from?', before: async () => {
      near ||= (await nearAndFar(account)).near;
      await startFrom(account, { startingPlace: '' });
    } },
    { name: 'nearest-settings', url: '/settings', ready: 'Where you start from', before: () => account.useProfile(), open: async (p) => {
      await p.getByLabel('Order of the new people on Today').selectOption('Nearest first');
      await expect(p.getByRole('button', { name: 'Use 28000 from your postal address' })).toBeVisible();
      await p.getByLabel('Where you start from', { exact: true }).scrollIntoViewIfNeeded();
    } },
    { name: 'nearest-companies', url: '/companies?sort=nearest', ready: 'have no distance', before: () => startFrom(account, { newContactsNearestFirst: true }) },
    { name: 'nearest-missing', url: '/companies?sort=nearest&place=missing', ready: 'Only companies without a distance.' },
    { name: 'nearest-people', url: '/people?sort=nearest', ready: 'has no distance' },
    { name: 'nearest-company', url: '/companies', ready: 'Cobblewick', open: async (p) => {
      await p.goto(`/companies/${near}`);
      await expect(p.getByText(/^about \d+ miles/).first()).toBeVisible();
    } },
    { name: 'nearest-today', url: '/', ready: 'New people to contact' },
    { name: 'check-mail-looking', url: '/companies', ready: 'Cobblewick', before: () => account.useMailbox(), open: async (p) => {
      await p.route('**/mailbox/check', () => new Promise(() => undefined), { times: 1 }); // never answers
      await p.getByRole('button', { name: 'Check mail' }).click();
      await expect(p.getByText('Checking your mail…')).toBeAttached();
    } },
    { name: 'check-mail-nothing', url: '/companies', ready: 'Cobblewick', open: press('Nothing new') },
    { name: 'check-mail-found', url: '/companies', ready: 'Cobblewick', open: async (p) => {
      await account.put(`/companies/${near}`, { ...(await account.get<{ company: object }>(`/companies/${near}`)).company, email: 'hello@cobblewick.example' });
      for (const text of ['Yes, call me', 'Tuesday is fine']) await account.post('/emails', {
        key: crypto.randomUUID(), companyId: near, to: 'hello@cobblewick.example', subject: 'Hello', body: `Hi. [mail reply: ${text}]`, includeFooter: true, followUp: false, evenIfRecent: true,
      });
      await press('2 new replies')(p);
    } },
    { name: 'check-mail-problem', url: '/companies', ready: 'Cobblewick', before: () => account.useMailbox({ imapHost: 'closed.example.com' }), open: press('mail') },
  ];
  return list;
};

/** The questions about a recent email and about a word are answers of the server. */
export const ASKS_FIRST = /\/api\/v1\/(emails|messages\/check)$/;

/** The screen "capture-ai-failed" shows what happens then. */
export const AI_FAILS = /\/capture\/propose$/;

export const SIGNED_OUT: Screen[] = [
  { name: 'sign-in', url: '/sign-in', ready: 'Create an account' },
  { name: 'register', url: '/register', ready: 'At least 12 characters' },
  { name: 'sign-in-help', url: '/sign-in', ready: 'Create an account', open: async (p) => {
    await p.getByRole('button', { name: 'Help with this page' }).click();
    await expect(p.getByRole('heading', { name: 'What this is for' })).toBeVisible();
    await expect(p.getByRole('button', { name: 'All help topics' })).toHaveCount(0); // they need the numbers of an account
  } },
  // Somebody who was signed in opens the app, and the server is asleep, or its database is older than the app. Last: the routes stay, and the newest one answers.
  { name: 'server-asleep', isBare: true, url: '/sign-in', ready: 'Create an account', open: async (p) => {
    await p.route('**/api/**', () => new Promise(() => undefined)); // never answers
    await p.evaluate(() => localStorage.setItem('bd-session', '1'));
    await p.goto('/');
    await expect(p.getByText('The server was asleep and is starting.')).toBeVisible();
  } },
  { name: 'server-updating', isBare: true, url: '/sign-in', ready: 'asleep', open: async (p) => {
    await p.route('**/api/**', (r) => r.fulfill({ status: 503, contentType: 'application/problem+json', json: { status: 503, code: 'database_outdated', detail: OUTDATED } }));
    await p.goto('/');
    await expect(p.getByRole('heading', { name: 'The app is being updated' })).toBeVisible();
  } },
];

/** As in TablesGate.cs. */
const OUTDATED = 'The app was updated, and its database is not ready yet. Nothing is lost. Please try again in a few minutes. ' +
  'If you manage this app and it stays like this: docs/DEPLOY.md explains what to do.';
export const UPDATING = /\/api\/v1\//;

export async function show(page: Page, screen: Screen): Promise<void> {
  await screen.before?.();
  await page.goto(screen.url);
  await expect(page.getByText(screen.ready).filter({ visible: true }).first()).toBeVisible();
  await screen.open?.(page);
  await expect(page.getByRole('status', { name: 'Loading' })).toHaveCount(0);
  await page.evaluate(() => document.fonts.ready);
}

/** Every step of importing a list, and the About page. */
export const importScreens = (): Screen[] => {
  const check = async (p: Page): Promise<void> => {
    await chooseFiles(p, STRANGE_FILE);
    await matchStrange(p);
    await p.getByRole('button', { name: 'Check the list' }).click();
    await expect(p.getByText('Nothing is saved yet.')).toBeVisible();
  };
  const at = (name: string, open?: Screen['open']): Screen => ({ name, url: '/companies/import', ready: 'Choose files', open });
  return [
    at('import'),
    at('import-columns', async (p) => {
      await chooseFiles(p, [EXAMPLE_FILE, SHEETS_FILE]);
      await expect(p.getByText('We chose “All” because')).toBeVisible();
      await expect(p.getByRole('list', { name: 'Columns' })).toHaveCount(2);
    }),
    at('import-wrong', async (p) => {
      await chooseFiles(p, STRANGE_FILE);
      await p.getByRole('combobox', { name: /^Who we work for / }).selectOption("Don't import");
      await p.getByRole('button', { name: 'Check the list' }).click();
      await expect(p.getByRole('alert')).toBeVisible();
    }),
    at('import-check', check),
    at('import-done', async (p) => {
      await check(p);
      await p.getByRole('button', { name: 'Import', exact: true }).click();
      await expect(p.getByRole('heading', { name: 'Done' })).toBeVisible();
    }),
    at('import-new-companies', async (p) => {
      await chooseFiles(p, EXAMPLE_FILE);
      await p.getByRole('button', { name: 'Check the list' }).click();
      const save = p.getByRole('button', { name: 'Import', exact: true });
      await expect(save.or(p.getByText('There is nothing new to import.'))).toBeVisible();
      // The screen is opened more than once, and only the first time there is something new.
      if (!(await save.count())) return void (await p.goto(seen));
      await save.click();
      await p.getByRole('button', { name: 'See the new companies' }).click();
      await expect(p.getByText('Only the companies you just imported.')).toBeVisible();
      seen = p.url();
    }),
    { name: 'about', url: '/about', ready: 'Created by' },
  ];
};
let seen = '';
export const NO_COMPANY = /import\/companies\/preview/;
