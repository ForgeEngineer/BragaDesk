import { lookAround } from './demo';
import { expect, newEmail, sql, test } from './fixtures';

// The last test of the demo, alone: afterwards nobody gets in any more.
test('when the demo is full it says so kindly, on both ways in', async ({ page, watch }) => {
  await lookAround(page); // one account to copy
  sql(`INSERT INTO "Accounts" SELECT (jsonb_populate_record(NULL::"Accounts", to_jsonb(a) || jsonb_build_object('Id', gen_random_uuid(), 'EndsUtc', now() + interval '1 day'))).*
    FROM (SELECT * FROM "Accounts" WHERE "EndsUtc" > now() LIMIT 1) a, generate_series(1, ${Number(process.env['BD_E2E_DEMO'])});`);
  await page.context().clearCookies();
  await page.evaluate(() => localStorage.clear());

  watch.expect(409, /\/demo\//);
  for (const width of [1280, 320]) {
    await page.setViewportSize({ width, height: 800 });
    await page.goto('/');
    await page.getByRole('button', { name: 'Look around' }).click();
    const said = page.getByRole('alert');
    await expect(said).toContainText('as many visitors as it can hold');
    await expect(said.getByRole('link', { name: 'the code on GitHub' })).toHaveAttribute('href', /^https:\/\/github\.com\//);
    await expect(page.getByRole('button', { name: 'Look around' })).toBeEnabled();
    // The message makes room for itself: nothing on the page lies over something else.
    const parts = [page.getByText('is a simple customer manager'), page.getByRole('button', { name: 'Look around' }), page.getByRole('main').getByRole('link', { name: 'Create an account' }), said, page.getByText('Nothing to fill in.')];
    const boxes = await Promise.all(parts.map(async (p) => (await p.boundingBox())!));
    for (const [i, a] of boxes.entries()) for (const b of boxes.slice(i + 1)) {
      expect(a.y + a.height <= b.y + 1 || a.x + a.width <= b.x + 1, `at ${width}: part ${i} is over part ${boxes.indexOf(b)}`).toBe(true);
    }
  }

  await page.goto('/register');
  await page.getByLabel('Your name').fill('Pat Moss');
  await page.getByLabel('Business name').fill('Moss Garden Care');
  await page.getByLabel('Email').fill(newEmail());
  await page.getByRole('textbox', { name: 'Password' }).fill('Only-For-The-Demo-1');
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByRole('alert')).toContainText('as many visitors as it can hold');
  await expect(page.getByLabel('Your name')).toHaveValue('Pat Moss');
});
