import { card, dayLabel, expect, expectCount, isoDay, row, test, view } from './fixtures';

const NAME = 'Tumbleweed Pet Grooming';
const panel = 'What happened?';

test('a call with a follow-up moves the company to Waiting on reply; their reply moves it out', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/companies?view=neverContacted');
  await expectCount(page, 'Never contacted', 12);

  // Two taps: Call, then the ready-made answer.
  await row(page, NAME).getByRole('link', { name: /^Call/ }).click();
  await expect(page.locator('html')).toHaveAttribute('data-opened', 'tel:7045550144');
  const dialog = page.getByRole('dialog', { name: panel });
  await expect(dialog.getByRole('button', { name: 'Call', exact: true })).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByRole('button', { name: 'I contacted them' })).toHaveAttribute('aria-pressed', 'true');
  await expect(dialog.getByLabel('Remind me to follow up')).toBeChecked();
  await expect(dialog.getByLabel('Follow up on')).toHaveValue(isoDay(7));
  await dialog.getByRole('button', { name: 'Called, no answer' }).click();
  await expect(dialog).toBeHidden();

  await expect(row(page, NAME)).toHaveCount(0);
  await expectCount(page, 'Never contacted', 11);
  await view(page, 'Waiting on reply').click();
  await expect(row(page, NAME)).toContainText(`Next: Follow up with ${NAME} · ${dayLabel(7)}`);

  await row(page, NAME).getByRole('button', { name: `What happened with ${NAME}?` }).click();
  await dialog.getByRole('button', { name: 'Call', exact: true }).click();
  await dialog.getByRole('button', { name: 'They contacted me' }).click();
  await expect(dialog.getByLabel('Remind me to follow up')).not.toBeChecked();
  await dialog.getByRole('textbox', { name: 'What happened' }).fill('Called back, wants a quote');
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(dialog).toBeHidden();
  await expect(row(page, NAME)).toHaveCount(0);
  await expectCount(page, 'Waiting on reply', 0);

  await page.goto(`/companies/${await account.companyId(NAME)}`);
  await expect(card(page, 'Timeline')).toContainText('Call from them');
  await expect(card(page, 'Timeline')).toContainText('Called back, wants a quote');
  await expect(card(page, 'Timeline')).toContainText('Called, no answer');
  await expect(card(page, 'Tasks')).toContainText(`Follow up with ${NAME}`);
});

test('the panel: with whom, when, no reminder, notes, and nothing lost on an empty text', async ({ page, account }) => {
  const company = await account.post('/companies', { name: 'Acme', source: 7 });
  await account.post('/people', { name: 'Ana Ruiz', companyId: company.id, email: 'ana@acme.example', source: 7 });
  await page.goto(`/companies/${company.id}`);
  await page.getByRole('button', { name: panel }).click();
  const dialog = page.getByRole('dialog', { name: panel });
  await dialog.getByRole('button', { name: 'Meeting' }).click();
  await dialog.getByRole('combobox', { name: 'Who' }).selectOption('Ana Ruiz');
  await dialog.getByLabel('Remind me to follow up').uncheck();
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();
  await expect(dialog.getByRole('alert')).toContainText('Write a few words');
  await dialog.getByRole('textbox', { name: 'What happened' }).fill('Walked the site');
  await dialog.getByRole('button', { name: 'Change' }).click();
  await dialog.getByLabel('When', { exact: true }).fill(`${isoDay(-1)}T09:30`);
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();
  // 9:30 on the ACCOUNT's clock, though this browser is in Tokyo.
  await expect(card(page, 'Timeline')).toContainText('Meeting with Ana Ruiz · Yesterday, 9:30 AM');
  await expect(card(page, 'Tasks')).toContainText('Nothing to do yet.');

  await page.getByRole('button', { name: panel }).click();
  await dialog.getByRole('button', { name: 'Note' }).click();
  await expect(dialog.getByRole('button', { name: 'I contacted them' })).toHaveCount(0);
  await expect(dialog.getByLabel('Remind me to follow up')).not.toBeChecked();
  await dialog.getByRole('textbox', { name: 'What happened' }).fill('Gate code at https://acme.example/gate. Ask first.');
  await dialog.getByRole('button', { name: 'Save', exact: true }).click();
  const link = card(page, 'Notes').getByRole('link', { name: 'https://acme.example/gate' });
  await expect(link).toHaveAttribute('href', 'https://acme.example/gate');
  await expect(link).toHaveAttribute('rel', 'noopener noreferrer');

  await card(page, 'Notes').getByRole('button', { name: /^Delete Note/ }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Delete' }).click();
  await expect(card(page, 'Notes')).toHaveCount(0);
});

test('tasks on a page: add, change, finish, reopen, delete', async ({ page, account }) => {
  const company = await account.post('/companies', { name: 'Acme', source: 7 });
  await page.goto(`/companies/${company.id}`);
  const tasks = card(page, 'Tasks');
  await tasks.getByRole('textbox', { name: 'New task' }).fill('Send photos');
  await tasks.getByLabel('When').fill(isoDay(1));
  await tasks.getByRole('button', { name: 'Add' }).click();
  await expect(tasks.getByRole('listitem')).toContainText('Send photos');
  await expect(tasks.getByRole('listitem')).toContainText('Tomorrow');

  await tasks.getByRole('button', { name: 'More for: Send photos' }).click();
  await tasks.getByRole('button', { name: 'Change name or date' }).click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('What to do').fill('Send the roof photos');
  await dialog.getByLabel('When').fill('');
  await dialog.getByRole('button', { name: 'Save' }).click();
  await expect(tasks.getByRole('listitem')).toContainText('Send the roof photos');
  await expect(tasks.getByRole('listitem')).toContainText('No date');

  await tasks.getByRole('button', { name: 'Done: Send the roof photos' }).click();
  await expect(tasks).toContainText('Nothing to do yet.');
  await tasks.getByText('Done (1)').click();
  await tasks.getByRole('button', { name: 'Reopen: Send the roof photos' }).click();
  await expect(tasks.getByRole('button', { name: 'Done: Send the roof photos' })).toBeVisible();

  await tasks.getByRole('button', { name: 'More for: Send the roof photos' }).click();
  await tasks.getByRole('button', { name: 'Delete' }).click();
  await dialog.getByRole('button', { name: 'Delete' }).click();
  await expect(tasks.getByRole('listitem')).toHaveCount(0);
});
