import { expect, expectCount, row, test, view } from './fixtures';

test('find a company by search, tag and preset view; Back restores the filters', async ({ page, account }) => {
  await account.importSamples();
  const customer = await account.companyId('Velvet Acorn');
  await account.put(`/companies/${customer}/status`, { status: 2 });
  await page.goto('/');
  await page.getByRole('link', { name: 'Companies', exact: true }).click();
  await expectCount(page, 'All', 12);

  const search = page.getByRole('searchbox', { name: 'Search companies' });
  await search.pressSequentially('bakery', { delay: 30 });
  await expect(page).toHaveURL('/companies?q=bakery');
  await expect(row(page, 'Copper Finch Bakery')).toBeVisible();
  await expect(page.getByRole('list', { name: 'Companies' }).getByRole('listitem')).toHaveCount(1);
  await expectCount(page, 'All', 1);
  await search.fill('');
  await expect(page).toHaveURL('/companies');

  await page.getByRole('combobox', { name: 'Filter by tag' }).selectOption({ label: 'cedar county (6)' });
  await page.getByLabel('Can be reached').check();
  await view(page, 'Customers').click();
  await expect(page).toHaveURL('/companies?tag=cedar%20county&reachable=true&view=customers');
  await expect(page.getByRole('list', { name: 'Companies' }).getByRole('listitem')).toHaveCount(1);

  await row(page, 'Velvet Acorn Interiors').getByRole('link', { name: 'Velvet Acorn Interiors', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Velvet Acorn Interiors', level: 1 })).toBeVisible();
  await page.goBack();
  await expect(page).toHaveURL('/companies?tag=cedar%20county&reachable=true&view=customers');
  await expect(page.getByRole('button', { name: 'Remove filter: cedar county' })).toBeVisible();
  await expect(page.getByLabel('Can be reached')).toBeChecked();
  await expect(view(page, 'Customers')).toHaveAttribute('aria-pressed', 'true');
  await expect(row(page, 'Velvet Acorn Interiors')).toBeVisible();

  // Each filter was a step of its own, and a link opens the same view.
  await page.goBack();
  await expect(page).toHaveURL('/companies?tag=cedar%20county&reachable=true');
  await expect(view(page, 'All')).toHaveAttribute('aria-pressed', 'true');
  await page.goto('/companies?q=acorn&view=customers');
  await expect(search).toHaveValue('acorn');
  await expect(row(page, 'Velvet Acorn Interiors')).toBeVisible();
});

test('two tags at once: chips, counts that follow the other filters, and Back', async ({ page, account }) => {
  for (const [name, tags] of [['Both Co', ['juniper county', 'hiring now']], ['County Co', ['juniper county']], ['Hiring Co', ['hiring now', 'roofing']]] as const) {
    await account.post('/companies', { name, tags, source: 7 });
  }
  const rows = page.getByRole('list', { name: 'Companies' }).getByRole('listitem');
  const tag = page.getByRole('combobox', { name: 'Filter by tag' });
  await page.goto('/companies');
  await tag.selectOption({ label: 'juniper county (2)' });
  await expect(rows).toHaveCount(2);
  await expect(tag.getByRole('option')).toHaveText(['Add another tag', 'hiring now (1)']); // roofing would leave nothing
  await tag.selectOption({ label: 'hiring now (1)' });
  await expect(page).toHaveURL('/companies?tag=juniper%20county&tag=hiring%20now');
  await expect(rows).toHaveCount(1);
  await expect(row(page, 'Both Co')).toBeVisible();
  await expectCount(page, 'All', 1);

  await page.getByRole('button', { name: 'Remove filter: juniper county' }).click();
  await expect(page).toHaveURL('/companies?tag=hiring%20now');
  await expect(rows).toHaveCount(2);
  await page.goBack();
  await expect(page).toHaveURL('/companies?tag=juniper%20county&tag=hiring%20now');
  await expect(page.getByRole('list', { name: 'Chosen tags' }).getByRole('listitem')).toHaveText(['juniper county', 'hiring now']);
  await expect(rows).toHaveCount(1);
});

test('people: two tags at once', async ({ page, account }) => {
  for (const [name, tags] of [['Ana', ['vip', 'local']], ['Ben', ['vip']]] as const) await account.post('/people', { name, tags, source: 7 });
  await page.goto('/people?tag=vip');
  await expect(page.getByRole('list', { name: 'People' }).getByRole('listitem')).toHaveCount(2);
  await page.getByRole('combobox', { name: 'Filter by tag' }).selectOption({ label: 'local (1)' });
  await expect(page.getByRole('list', { name: 'People' }).getByRole('listitem')).toHaveCount(1);
  await page.getByRole('button', { name: 'Remove filter: vip' }).click();
  await expect(page).toHaveURL('/people?tag=local');
});

test('never contacted: the best to contact come first, and no empty "next step"', async ({ page, account }) => {
  const add = (name: string, more = {}) => account.post('/companies', { name, source: 7, ...more });
  await add('Aa nothing');
  await add('Bb phone only', { phone: '704-555-0101' });
  const named = await add('Zz with a person');
  const person = await account.post('/people', { name: 'Ana', companyId: named.id, email: 'ana@zz.example', source: 7 });
  await account.put(`/companies/${named.id}/primary-contact`, { personId: person.id });
  const deal = await add('Cc with a deal', { phone: '704-555-0102' });
  await account.post('/deals', { title: 'New sign', companyId: deal.id });

  const names = page.getByRole('list', { name: 'Companies' }).locator('.name > a');
  const order = page.getByRole('combobox', { name: 'Order' });
  await page.goto('/companies');
  await expect(names).toHaveText(['Aa nothing', 'Bb phone only', 'Cc with a deal', 'Zz with a person']);
  await view(page, 'Never contacted').click();
  await expect(names).toHaveText(['Zz with a person', 'Bb phone only', 'Cc with a deal', 'Aa nothing']);
  await expect(order.locator('option:checked')).toHaveText('Best to contact first');
  await expect(row(page, 'Aa nothing')).not.toContainText('No next step yet');
  await expect(row(page, 'Cc with a deal')).toContainText('No next step yet');

  await order.selectOption('Name');
  await expect(page).toHaveURL('/companies?view=neverContacted&sort=name');
  await expect(names).toHaveText(['Aa nothing', 'Bb phone only', 'Cc with a deal', 'Zz with a person']);
  await order.selectOption('Recently updated');
  await expect(names.first()).toHaveText('Cc with a deal');
  await page.goBack();
  await expect(page).toHaveURL('/companies?view=neverContacted&sort=name');
});

test('one tap uses the main contact first, then the company, and shows only what exists', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/companies');
  const plumbing = row(page, 'Blue Lantern Plumbing');
  await expect(plumbing).toContainText('Mapleton · Plumbing and drain services');
  await expect(plumbing).toContainText('Tessa Quillfeather');
  await expect(plumbing.getByRole('link', { name: 'Call Blue Lantern Plumbing' })).toHaveAttribute('href', 'tel:7045550111');
  await expect(plumbing.getByRole('link', { name: 'LinkedIn Tessa Quillfeather' })).toHaveAttribute('rel', 'noopener noreferrer');

  const pets = row(page, 'Tumbleweed Pet Grooming');
  await expect(pets.getByRole('link', { name: /^Call/ })).toBeVisible();
  await expect(pets.getByRole('link', { name: /^(Email|LinkedIn)/ })).toHaveCount(0);

  const { items } = await account.get<{ items: { id: string }[] }>('/people?search=Quillfeather');
  await account.put(`/people/${items[0].id}`, { name: 'Tessa Quillfeather', phone: '704-555-0199', source: 6 });
  await page.reload();
  await expect(plumbing.getByRole('link', { name: 'Call Tessa Quillfeather' })).toHaveAttribute('href', 'tel:7045550199');
});

test('people: search, filters and the way to their company', async ({ page, account }) => {
  await account.importSamples();
  await page.goto('/companies');
  await page.getByRole('link', { name: 'People', exact: true }).click();
  await page.getByRole('searchbox', { name: 'Search people' }).fill('stonebridge');
  await expect(page).toHaveURL('/people?q=stonebridge');
  await expect(page.getByRole('list', { name: 'People' }).getByRole('listitem')).toHaveCount(3);
  const tag = page.getByRole('combobox', { name: 'Filter by tag' });
  await tag.selectOption(await tag.getByRole('option', { name: /confidence-high/ }).getAttribute('value'));
  await expect(page).toHaveURL('/people?q=stonebridge&tag=confidence-high');
  await page.getByRole('combobox', { name: 'Status' }).selectOption('Customer');
  await expect(page.getByText('Nobody matches.')).toBeVisible();
  await page.getByRole('button', { name: 'Clear the filters' }).click();
  await expect(page).toHaveURL('/people');
  await row(page, 'Dell Farrow').getByRole('link', { name: 'Stonebridge Fence & Deck' }).click();
  await expect(page.getByRole('heading', { name: 'Stonebridge Fence & Deck', level: 1 })).toBeVisible();
});

test('1,500 companies: quick lists, pages in the URL', async ({ page, account }) => {
  test.slow();
  const lines = Array.from({ length: 1500 }, (_, i) => `Company ${String(i).padStart(4, '0')},Mapleton,Roofing,704-555-${String(i).padStart(4, '0')},Person ${i}`);
  await account.import('many.csv', Buffer.from(['Company,City,Industry,Phone,Person 1 Name', ...lines].join('\n')), 'big county');
  await page.goto('/companies');
  await expect(row(page, 'Company 0000')).toBeVisible();
  await expect(page.getByText('1–25 of 1,500')).toBeVisible();

  const timed = async (action: () => Promise<unknown>, done: () => Promise<unknown>): Promise<number> => {
    const start = Date.now();
    await action();
    await done();
    return Date.now() - start;
  };
  const times = {
    next: await timed(() => page.getByRole('button', { name: 'Next' }).click(), () => expect(row(page, 'Company 0025')).toBeVisible()),
    search: await timed(() => page.getByRole('searchbox').fill('0777'), () => expect(row(page, 'Company 0777')).toBeVisible()),
    view: await timed(() => view(page, 'Never contacted').click(), () => expect(view(page, 'Never contacted')).toHaveAttribute('aria-pressed', 'true')),
    tag: await timed(() => page.getByRole('combobox', { name: 'Filter by tag' }).selectOption('big county'), () => expect(page.getByRole('list', { name: 'Chosen tags' })).toBeVisible()),
    best: await timed(() => page.getByRole('searchbox').fill(''), () => expect(page.getByText('1–25 of 1,500')).toBeVisible()),
  };
  console.log(`1,500 companies, in ms: ${JSON.stringify(times)}`);
  for (const [what, ms] of Object.entries(times)) expect(ms, what).toBeLessThan(1500);

  await page.goto('/companies?page=60');
  await expect(row(page, 'Company 1499')).toBeVisible();
  await expect(page.getByRole('button', { name: 'Next' })).toBeDisabled();
});

test('empty and error states say what to do', async ({ page, account, watch }) => {
  void account;
  await page.goto('/companies');
  await expect(page.getByText('No companies yet.')).toBeVisible();
  await page.goto('/people');
  await expect(page.getByText('Nobody here yet.')).toBeVisible();

  watch.expect(500, /\/api\/v1\/people\?/);
  await page.route(/\/api\/v1\/people\?/, (r) => r.fulfill({ status: 500, json: { title: 'secret stack' } }));
  await page.getByRole('searchbox').fill('x');
  await expect(page.getByRole('alert')).toContainText('Something went wrong on our side');
  await page.unroute(/\/api\/v1\/people\?/);
  await page.getByRole('button', { name: 'Try again' }).click();
  await expect(page.getByText('Nobody matches.')).toBeVisible();
});
