import { PASSWORD, card, expect, isoDay, openMenu, test } from './fixtures';

test('account settings: a new follow-up uses the new number of days', async ({ page, account }) => {
  const acme = await account.post('/companies', { name: 'Acme', source: 7 });
  await page.goto('/');
  await openMenu(page);
  await page.getByRole('link', { name: 'Settings' }).click();
  await expect(page.getByRole('heading', { name: 'Settings', level: 1 })).toBeVisible();
  const form = card(page, 'Account');
  const days = form.getByLabel('Days until a follow-up');
  await expect(days).toHaveValue('7');
  await days.fill('999');
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(form).toContainText('Write a whole number from 1 to 90.');
  await expect(days).toBeFocused();
  await days.fill('3');
  await form.getByLabel('Business name').fill('Pat Renamed');
  await form.getByLabel('Time zone').selectOption({ label: 'Central (Chicago)' });
  await form.getByRole('button', { name: 'Save account' }).click();
  await expect(page.getByText('Account saved.')).toBeVisible();
  await openMenu(page);
  await expect(page.getByText('Pat Renamed')).toBeVisible();

  // In the same visit, without a reload. Same day in Chicago and New York but for one hour a night.
  await account.put('/account/settings', { timeZoneId: 'America/New_York', followUpCadenceDays: 3, followUpMaxAttempts: 3, staleDealDays: 14 });
  await page.goto(`/companies/${acme.id}`);
  await page.getByRole('button', { name: 'What happened?' }).click();
  await page.getByRole('dialog').getByRole('button', { name: 'Call', exact: true }).click();
  await expect(page.getByRole('dialog').getByLabel('Follow up on')).toHaveValue(isoDay(3));
  await page.getByRole('dialog').getByRole('button', { name: 'Called, no answer' }).click();
  await expect(card(page, 'Tasks')).toContainText('Follow up with Acme');
  const { items } = await account.get<{ items: { dueOn: string }[] }>('/tasks');
  expect(items.map((t) => t.dueOn)).toEqual([isoDay(3)]);
});

test('AI settings: off at first, limits, my work and the words to avoid', async ({ page, account }) => {
  await page.goto('/settings');
  const form = card(page, 'AI');
  await expect(form.getByLabel('Use AI')).not.toBeChecked();
  await expect(form).toContainText('Used this month: $0 of $10.');
  await form.getByLabel('Use AI').check();
  await form.getByLabel('Most to spend in a day').fill('900');
  await form.getByRole('button', { name: 'Save AI settings' }).click();
  await expect(form.getByLabel('Most to spend in a day')).toBeFocused();
  await expect(form).toContainText('Write an amount from 0 to 50.');
  await form.getByLabel('Most to spend in a day').fill('$0.01');
  await form.getByLabel('About my work').fill('I repair roofs.');
  await form.getByLabel('Words to never use').fill('synergy\n\n leverage ');
  await form.getByRole('button', { name: 'Save AI settings' }).click();
  await expect(page.getByText('AI settings saved.')).toBeVisible();
  const saved = await account.get<object>('/account/settings');
  expect(saved).toMatchObject({ aiEnabled: true, aiDailyCapUsd: 0.01, aiMonthlyCapUsd: 10, aboutMyWork: 'I repair roofs.', neverUseWords: ['synergy', 'leverage'], followUpCadenceDays: 7 });

  // The made-up AI costs $0.000355 a reading: near the limit first, then at it.
  const read = () => account.post('/capture/propose', { text: 'Called about the roof' });
  for (let i = 0; i < 23; i++) await read();
  await page.reload();
  await expect(form).toContainText("The AI has used most of today's limit.");
  for (let i = 0; i < 6; i++) await read();
  await page.reload();
  await expect(form).toContainText("AI has reached today's limit of $0.01.");
  await page.goto('/');
  await page.getByRole('textbox', { name: 'What happened?' }).fill('Called about the roof');
  await page.getByRole('button', { name: 'Continue' }).click();
  await expect(page.getByRole('dialog', { name: 'What happened?' })).toContainText("AI has reached today's limit");
});

test('someone who is not the owner sees the account but cannot change it', async ({ page, account }) => {
  void account;
  await page.route('**/auth/me', async (r) => {
    const response = await r.fetch();
    await r.fulfill({ response, json: { ...(await response.json()), role: 'Member' } });
  });
  await page.goto('/settings');
  const form = card(page, 'Account');
  await expect(form).toContainText('Only the owner of the account can change these.');
  await expect(form.getByLabel('Days until a follow-up')).toBeDisabled();
  await expect(form.getByRole('button', { name: 'Save account' })).toHaveCount(0);
  await expect(card(page, 'Profile').getByLabel('Your name')).toBeEnabled();
});

test('change password: other sessions end, the old password stops working, this one goes on', async ({ page, account, watch, playwright }) => {
  const NEW = 'N3w-Staple-Battery!';
  // The same person somewhere else.
  const elsewhere = await playwright.request.newContext({ baseURL: process.env['BD_E2E_ORIGIN'], ignoreHTTPSErrors: true });
  const signIn = (password: string) => elsewhere.post('/api/v1/auth/login', { data: { email: account.email, password } });
  const refresh = () => elsewhere.post('/api/v1/auth/refresh', { headers: { 'X-BD-CSRF': '1', Origin: process.env['BD_E2E_ORIGIN']! } });
  expect((await signIn(PASSWORD)).status()).toBe(200);
  expect((await refresh()).status()).toBe(200);

  watch.expect(422, /change-password/);
  await page.goto('/settings');
  const form = card(page, 'Profile');
  await form.getByLabel('Your name').fill('Pat Newname');
  await form.getByRole('button', { name: 'Save name' }).click();
  await expect(page.getByText('Name saved.')).toBeVisible();

  const current = form.getByRole('textbox', { name: 'Current password' });
  const next = form.getByRole('textbox', { name: 'New password' });
  const submit = form.getByRole('button', { name: 'Change password' });
  await current.fill('wrong');
  await next.fill(NEW);
  await submit.click();
  await expect(current).toHaveAttribute('aria-invalid', 'true');
  await current.fill(PASSWORD);
  await next.fill('short');
  await submit.click();
  await expect(form).toContainText(/must be at least 12 characters/);
  await next.fill(NEW);
  await submit.click();
  await expect(page.getByText('Password changed.')).toBeVisible();
  await expect(current).toHaveValue('');

  expect((await refresh()).status()).toBe(401);
  expect((await signIn(PASSWORD)).status()).toBe(401);
  expect((await signIn(NEW)).status()).toBe(200);
  await page.reload();
  await expect(page.getByRole('heading', { name: 'Settings' })).toBeVisible();
  await openMenu(page);
  await expect(page.getByText('Pat Newname')).toBeVisible();
  await elsewhere.dispose();
});
