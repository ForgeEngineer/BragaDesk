import { Account, card, expect, row, test } from './fixtures';

test('create, edit and delete a company', async ({ page, account }) => {
  void account;
  await page.goto('/companies');
  await page.getByRole('button', { name: 'New company' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(dialog).toContainText('Write the company name.');
  await dialog.getByLabel('Company name').fill('Acme Roofing');
  await dialog.getByLabel('Phone').fill('704-555-0100');
  await dialog.getByLabel('City').fill('Mapleton');
  await dialog.getByRole('button', { name: 'Save' }).click();

  // The next thing to know about them. Skipping is fine.
  await expect(page.getByRole('dialog', { name: 'Who do you talk to there?' })).toContainText('Acme Roofing is saved.');
  await dialog.getByRole('button', { name: 'Skip' }).click();
  await expect(page.getByRole('heading', { name: 'Acme Roofing', level: 1 })).toBeVisible();

  await page.getByRole('button', { name: 'Edit', exact: true }).click();
  await expect(dialog.getByLabel('Phone')).toHaveValue('704-555-0100');
  await dialog.getByLabel('Company name').fill('Acme Roofing & Siding');
  await dialog.getByLabel('Website', { exact: true }).fill('acme.example');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('heading', { name: 'Acme Roofing & Siding', level: 1 })).toBeVisible();
  await expect(card(page, 'Contact details').getByRole('link', { name: 'acme.example' })).toHaveAttribute('href', 'https://acme.example/');

  await page.getByRole('combobox', { name: 'Status' }).selectOption('Customer');
  await page.getByRole('combobox', { name: 'Add a tag' }).fill('Roofing');
  await page.getByRole('button', { name: 'Add', exact: true }).first().click();
  await expect(page.getByRole('button', { name: 'Remove tag roofing' })).toBeVisible();
  await page.reload();
  await expect(page.getByRole('combobox', { name: 'Status' })).toHaveValue(/2/);
  await page.getByRole('button', { name: 'Remove tag roofing' }).click();
  await expect(page.getByRole('button', { name: 'Remove tag roofing' })).toHaveCount(0);

  await page.getByRole('button', { name: 'Delete company' }).click();
  await dialog.getByRole('button', { name: 'Cancel' }).click();
  await expect(dialog).toHaveCount(0);
  await page.getByRole('button', { name: 'Delete company' }).click();
  await dialog.getByRole('button', { name: 'Delete company' }).click();
  await expect(page).toHaveURL('/companies');
  await expect(page.getByText('No companies yet.')).toBeVisible();
});

test('create, edit and delete a person, and move them between companies', async ({ page, account }) => {
  await account.post('/companies', { name: 'Acme', source: 7 });
  await account.post('/companies', { name: 'Zenith', source: 7 });
  await page.goto('/people');
  await page.getByRole('button', { name: 'New person' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('textbox', { name: 'Name (required)' }).fill('Ana Ruiz');
  await dialog.getByLabel('Job title').fill('Owner');
  await dialog.getByRole('textbox', { name: 'Company' }).fill('acm');
  await dialog.getByRole('button', { name: 'Acme' }).click();
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('heading', { name: 'Ana Ruiz', level: 1 })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Acme', exact: true })).toBeVisible();
  await expect(page.getByText('(from Acme)')).toBeVisible();

  await page.getByRole('button', { name: 'Edit', exact: true }).click();
  await dialog.getByLabel('Email').fill('ana@zenith.example');
  await dialog.getByRole('button', { name: 'Remove' }).click();
  await dialog.getByRole('textbox', { name: 'Company' }).fill('zen');
  await dialog.getByRole('button', { name: 'Zenith' }).click();
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(page.getByRole('link', { name: 'Zenith', exact: true })).toBeVisible();
  await expect(page.getByRole('button', { name: 'Email Ana Ruiz' })).toBeVisible();

  await page.getByRole('button', { name: 'Delete person' }).click();
  await dialog.getByRole('button', { name: 'Delete person' }).click();
  await expect(page).toHaveURL('/people');
  await expect(page.getByText('Nobody here yet.')).toBeVisible();
});

test('swap the main contact', async ({ page, account }) => {
  await account.importSamples();
  await page.goto(`/companies/${await account.companyId('Stonebridge')}`);
  const people = card(page, 'People');
  await expect(people.getByRole('listitem').first()).toContainText('Marguerite Oakshott');
  await expect(people.getByText('Main contact', { exact: true })).toHaveCount(1);
  await people.getByRole('button', { name: 'Make main contact: Ines Calloway' }).click();
  await expect(people.getByRole('listitem').first()).toContainText('Ines Calloway');
  await expect(people.getByRole('listitem').first()).toContainText('Main contact');
  await expect(people.getByText('Main contact', { exact: true })).toHaveCount(1);
  await page.goto('/companies?q=stonebridge');
  await expect(row(page, 'Stonebridge Fence & Deck')).toContainText('Ines Calloway');
});

test('a company with people and deals explains why it cannot be deleted', async ({ page, account, watch }) => {
  const company = await account.post('/companies', { name: 'Acme', source: 7 });
  await account.post('/people', { name: 'Ana', companyId: company.id, source: 7 });
  await account.post('/deals', { title: 'New roof', companyId: company.id, value: 12500.5 });
  watch.expect(409, /\/companies\//);
  await page.goto(`/companies/${company.id}`);
  await expect(card(page, 'Deals')).toContainText('New roof');
  await expect(card(page, 'Deals')).toContainText('New · $12,500.50');
  await page.getByRole('button', { name: 'Delete company' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Delete company' }).click();
  await expect(page.getByRole('dialog')).toContainText('Acme still has 1 person and 1 open deal.');
  await page.getByRole('dialog').getByRole('button', { name: 'OK' }).click();
  await expect(page.getByRole('heading', { name: 'Acme', level: 1 })).toBeVisible();
});

test('Do not contact turns the contact buttons off, with the reason', async ({ page, account }) => {
  await account.importSamples();
  const id = await account.companyId('Blue Lantern');
  await page.goto(`/companies/${id}`);
  await expect(page.getByRole('link', { name: 'Call Blue Lantern Plumbing' })).toBeVisible();
  await page.getByRole('checkbox', { name: 'Do not contact' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Do not contact' }).click();
  await expect(page.getByText('Do not contact. Call, Email and LinkedIn are turned off.')).toBeVisible();
  await expect(page.getByRole('checkbox', { name: 'Do not contact' })).toBeChecked();
  await expect(page.locator('a[href^="tel:"], a[href^="mailto:"], a[href*="linkedin"]')).toHaveCount(0);
  await expect(page.getByRole('button', { name: 'Call: off, marked Do not contact' }).first()).toBeDisabled();

  await page.getByRole('button', { name: 'What happened?' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByRole('button', { name: 'Call', exact: true }).click();
  await expect(dialog.getByRole('button', { name: 'I contacted them' })).toBeDisabled();
  await expect(dialog).toContainText('you can only log that they contacted you');
  await expect(dialog.getByLabel('Remind me to follow up')).toHaveCount(0);
  await dialog.getByRole('button', { name: 'Close' }).click();

  // The people of the company too, and the row in the list.
  await page.getByRole('link', { name: 'Orin Baxley' }).click();
  await expect(page.getByText('Blue Lantern Plumbing is marked Do not contact')).toBeVisible();
  await expect(page.getByRole('button', { name: 'LinkedIn: off, marked Do not contact' })).toBeDisabled();
  await page.goto('/companies?q=blue');
  await expect(row(page, 'Blue Lantern Plumbing')).toContainText('Do not contact');
  await expect(row(page, 'Blue Lantern Plumbing').getByRole('button', { name: /^Call: off/ })).toBeDisabled();
});

test('the long import note shows its first lines, then everything', async ({ page, account }) => {
  await account.importSamples();
  await page.goto(`/companies/${await account.companyId('Blue Lantern')}`);
  const note = card(page, 'Notes');
  await expect(note).toContainText('The lantern over the front door');
  const text = note.locator('p.bd-break').first();
  const short = (await text.boundingBox())!.height;
  await note.getByRole('button', { name: 'Show more' }).click();
  await expect(note.getByRole('link').first()).toHaveAttribute('href', /^https:\/\//);
  expect((await text.boundingBox())!.height).toBeGreaterThan(short);
  for (const link of await note.getByRole('link').all()) await expect(link).toHaveAttribute('rel', 'noopener noreferrer');
});

test("another account's company does not open", async ({ page, account, watch, playwright }) => {
  void account;
  const http = await playwright.request.newContext({ baseURL: process.env['BD_E2E_ORIGIN'], ignoreHTTPSErrors: true });
  const stranger = await new Account(http).register('Someone Else', 'Other Co');
  const theirs = await stranger.post('/companies', { name: 'Secret Co', source: 7 });
  const person = await stranger.post('/people', { name: 'Secret Person', source: 7 });
  watch.expect(404, new RegExp(`${theirs.id}|${person.id}`));
  await page.goto(`/companies/${theirs.id}`);
  await expect(page.getByRole('heading', { name: "We can't find this company" })).toBeVisible();
  await page.goto(`/people/${person.id}`);
  await expect(page.getByRole('heading', { name: "We can't find this person" })).toBeVisible();
  await expect(page.getByText('Secret')).toHaveCount(0);
  await http.dispose();
});
