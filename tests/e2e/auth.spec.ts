import { APP_NAME } from '../../src/BragaDesk.PWA/src/app/app-info';
import { PASSWORD, expect, newEmail, openMenu, test } from './fixtures';

const REFRESH = /\/auth\/refresh$/;

test('register, sign out, sign in, reload and still signed in', async ({ page }) => {
  const email = newEmail();
  await page.goto('/');
  await expect(page).toHaveURL('/sign-in');
  await expect(page).toHaveTitle(`Sign in · ${APP_NAME}`);
  await page.getByRole('link', { name: 'Create an account' }).click();
  await page.getByLabel('Your name').fill('Pat Owner');
  await page.getByLabel('Business name').fill('Pat & Co');
  await page.getByLabel('Email').fill(email);
  await page.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await page.getByRole('button', { name: 'Create account' }).click();
  await page.getByRole('dialog', { name: /^What .* does for you$/ }).getByRole('button', { name: 'Skip' }).click();
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();

  await openMenu(page);
  await expect(page.getByText('Pat & Co')).toBeVisible();
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page.getByRole('heading', { name: 'Sign in' })).toBeVisible();
  await page.goto('/companies');
  await expect(page).toHaveURL(/\/sign-in\?returnUrl=%2Fcompanies$/);

  await page.getByLabel('Email').fill(email);
  await page.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL('/companies');

  await page.reload();
  await expect(page.getByRole('heading', { name: 'Companies', level: 1 })).toBeVisible();
  await expect(page).toHaveURL('/companies');
});

test('a wrong password and a weak one are explained', async ({ page, watch }) => {
  watch.expect(401, /auth\/login/);
  watch.expect(422, /auth\/register/);
  await page.goto('/sign-in');
  await page.getByLabel('Email').fill(newEmail());
  await page.getByRole('textbox', { name: 'Password' }).fill('nope');
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('alert')).toContainText('Sign-in failed');

  await page.goto('/register');
  await expect(page.getByText('At least 12 characters')).toBeVisible();
  await page.getByLabel('Your name').fill('Pat');
  await page.getByLabel('Business name').fill('Pat & Co');
  await page.getByLabel('Email').fill(newEmail());
  await page.getByRole('textbox', { name: 'Password' }).fill('short');
  await page.getByRole('button', { name: 'Create account' }).click();
  await expect(page.getByText(/must be at least 12 characters/)).toBeVisible();
});

test('register is hidden and closed when the API says so', async ({ page }) => {
  await page.route('**/auth/registration', (r) => r.fulfill({ json: { isOpen: false, passwordMinLength: 12 } }));
  await page.goto('/register');
  await expect(page).toHaveURL('/sign-in');
  await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible();
  await expect(page.getByRole('link', { name: 'Create an account' })).toHaveCount(0);
});

test('the access token is never stored, and an expired one is renewed once for all requests', async ({ page, account, watch }) => {
  await account.post('/companies', { name: 'Acme', source: 7 });
  let refreshes = 0;
  page.on('request', (r) => { if (REFRESH.test(r.url())) refreshes++; });
  await page.goto('/');
  await expect(page.getByRole('heading', { name: "You're all caught up" })).toBeVisible();
  expect(refreshes).toBe(1);
  const stored = await page.evaluate(() => JSON.stringify({ ...localStorage, ...sessionStorage }) + document.cookie);
  expect(stored).not.toContain('eyJ');

  // Every request with the first token is refused, as if it had expired.
  watch.expect(401, /\/api\/v1\/companies/);
  let first: string | undefined;
  await page.route(/\/api\/v1\/companies/, async (r) => {
    const sent = r.request().headers()['authorization'];
    first ??= sent;
    if (sent === first) await r.fulfill({ status: 401, json: {} });
    else await r.continue();
  });
  await page.getByRole('link', { name: 'Companies', exact: true }).click();
  await expect(page).toHaveURL(/\/companies/); // Today shows Acme too
  await expect(page.getByRole('link', { name: 'Acme', exact: true })).toBeVisible();
  expect(refreshes).toBe(2);
});

test('signing out in one tab signs out the others', async ({ page, account, context, watch }) => {
  void account;
  const second = await context.newPage();
  watch.add(second);
  await Promise.all([page.goto('/companies'), second.goto('/')]); // both refresh at once: neither may break the session
  await expect(second.getByRole('heading', { name: /^Good / })).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Companies', level: 1 })).toBeVisible();

  await openMenu(page);
  await page.getByRole('button', { name: 'Sign out' }).click();
  await expect(page).toHaveURL('/sign-in');
  await expect(second).toHaveURL('/sign-in');
});

test('reloading again and again does not end the session', async ({ page, account }) => {
  void account;
  await page.goto('/');
  for (let i = 0; i < 6; i++) {
    // Leaves while the refresh is on its way.
    const sent = page.waitForRequest(REFRESH);
    await page.reload({ waitUntil: 'commit' });
    await sent;
  }
  await page.reload();
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();
});

test('a session that ended comes back to the same page after signing in', async ({ page, account, context, watch }) => {
  await page.goto('/companies?tag=x');
  await expect(page.getByText('No companies match.')).toBeVisible();
  await context.clearCookies();
  watch.expect(401, REFRESH);
  await page.reload();
  await expect(page).toHaveURL(/sign-in\?returnUrl=/);
  await page.getByLabel('Email').fill(account.email);
  await page.getByRole('textbox', { name: 'Password' }).fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page).toHaveURL('/companies?tag=x');
});

test('a server that is away is explained and can be tried again', async ({ page, account, watch }) => {
  void account;
  watch.expect(502, /\/api\//);
  await page.route('**/api/**', (r) => r.fulfill({ status: 502 }));
  await page.goto('/');
  await expect(page.getByRole('heading', { name: "Can't reach the server" })).toBeVisible();
  await page.unroute('**/api/**');
  await page.getByRole('button', { name: 'Try again' }).click();
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();
});

test('while the server wakes up there is something on the screen at once, and after a while it says why', async ({ page, account }) => {
  void account;
  let answer = (): void => undefined;
  const awake = new Promise<void>((resolve) => (answer = resolve));
  await page.route(REFRESH, async (r) => {
    await awake;
    await r.continue();
  });
  await page.goto('/companies');
  await expect(page.getByRole('status').filter({ hasText: 'Opening…' })).toBeVisible();
  await expect(page.getByText('The server was asleep and is starting.')).toBeVisible();
  answer();
  await expect(page.getByRole('heading', { name: 'Companies', level: 1 })).toBeVisible();
  await expect(page.getByText('The server was asleep')).toHaveCount(0);
});

test('before the app itself runs, the page is not empty either', async ({ page }) => {
  await page.route(/\/main-.*\.js$/, (r) => r.fulfill({ contentType: 'text/javascript', body: '' }));
  await page.goto('/');
  await expect(page.getByRole('status')).toHaveText('Opening…');
});

test('a database that is older than the app is explained in the words of the server', async ({ page, account, watch }) => {
  void account;
  watch.expect(503, /\/api\//);
  const detail = 'The app was updated, and its database is not ready yet. Please try again in a few minutes.';
  await page.route('**/api/**', (r) => r.fulfill({ status: 503, contentType: 'application/problem+json', json: { status: 503, code: 'database_outdated', detail } }));
  await page.goto('/');
  await expect(page.getByRole('heading', { name: 'The app is being updated' })).toBeVisible();
  await expect(page.getByText(detail)).toBeVisible();
  await page.unroute('**/api/**');
  await page.getByRole('button', { name: 'Try again' }).click();
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();
});

test('a page whose code is gone after an update is loaded again once, and then it is explained', async ({ page, account, watch }) => {
  void account;
  watch.expectSaid(/dynamically imported module: gone/);
  await page.goto('/');
  await expect(page.getByRole('heading', { name: /^Good / })).toBeVisible();
  // Every file that is not there yet fails from now on, as after an upload of a newer version.
  await page.route(/\/chunk-.*\.js$/, (r) => r.fulfill({ contentType: 'text/javascript', body: 'throw new TypeError("Failed to fetch dynamically imported module: gone")' }));
  let loads = 0;
  page.on('load', () => loads++);
  await page.evaluate(() => {
    history.pushState(null, '', '/deals');
    dispatchEvent(new PopStateEvent('popstate'));
  });
  await expect.poll(() => loads).toBe(1);
  await expect(page.getByText('This part of the app could not be loaded.').first()).toBeVisible();
  expect(loads).toBe(1);
});
