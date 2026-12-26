import { APIRequestContext, Locator, Page, expect, test as base } from '@playwright/test';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

export { expect };
export const PASSWORD = 'Corr3ct-Horse-Battery';

export const newEmail = (): string => `e2e-${crypto.randomUUID()}@example.test`;

/** Fails a test on any console error and any 4xx/5xx answer it did not announce. */
export class Watch {
  private readonly found: string[] = [];
  private readonly expected: { status: number; url: RegExp }[] = [];

  constructor(page: Page) {
    this.add(page);
  }

  add(page: Page): void {
    page.on('pageerror', (e) => this.found.push(`page error: ${e.message}`));
    page.on('response', (r) => {
      if (r.status() >= 400 && !this.isExpected(r.status(), r.url())) this.found.push(`${r.status()} ${r.request().method()} ${r.url()}`);
    });
    page.on('console', (m) => {
      if (m.type() !== 'error') return;
      const status = Number(/status of (\d{3})/.exec(m.text())?.[1]);
      if (status && this.isExpected(status, m.location().url)) return;
      this.found.push(`console: ${m.text()} (${m.location().url})`);
    });
  }

  expect(status: number, url: RegExp): void {
    this.expected.push({ status, url });
  }

  private isExpected = (status: number, url: string): boolean => this.expected.some((e) => e.status === status && e.url.test(url));

  check(): void {
    expect(this.found, 'console errors and unexpected answers').toEqual([]);
  }
}

/** An account of its own, set up through the API with the page's cookies: opening the app finds it signed in. */
export class Account {
  private token = '';
  readonly email = newEmail();

  constructor(private readonly http: APIRequestContext) {}

  async register(name = 'Pat Owner', accountName = 'Pat & Co'): Promise<this> {
    const body = await this.send<{ accessToken: string }>('POST', '/auth/register', { email: this.email, password: PASSWORD, name, accountName });
    this.token = body.accessToken;
    return this;
  }

  /** As if used for a while: the introduction seen (1) and "Getting started" hidden (2). */
  async notNew(parts = [1, 2]): Promise<this> {
    for (const part of parts) await this.send('POST', '/auth/me/welcome', { part });
    return this;
  }

  async send<T>(method: string, path: string, data?: unknown): Promise<T> {
    const response = await this.http.fetch(`/api/v1${path}`, { method, data, headers: this.headers() });
    expect(response.ok(), `${method} ${path}: ${response.status()} ${await response.text()}`).toBe(true);
    return (response.status() === 204 ? undefined : await response.json()) as T;
  }

  post = <T = { id: string }>(path: string, data: unknown): Promise<T> => this.send<T>('POST', path, data);
  put = <T = { id: string }>(path: string, data: unknown): Promise<T> => this.send<T>('PUT', path, data);
  get = <T>(path: string): Promise<T> => this.send<T>('GET', path);

  /** The two sample files, each with its county as a tag: 12 companies. */
  async importSamples(): Promise<void> {
    for (const county of ['maple', 'cedar']) {
      const path = fileURLToPath(new URL(`../../seed/${county}-county-prospects.xlsx`, import.meta.url));
      await this.import(`${county}.xlsx`, readFileSync(path), `${county} county`);
    }
  }

  async import(name: string, buffer: Buffer, extraTag: string): Promise<void> {
    const file = { name, mimeType: 'application/octet-stream', buffer };
    const send = async (step: string, more = {}): Promise<{ fileHash: string }> => {
      const response = await this.http.post(`/api/v1/import/companies/${step}`, { headers: this.headers(), multipart: { file, extraTag, ...more } });
      expect(response.ok(), await response.text()).toBe(true);
      return response.json();
    };
    const { fileHash } = await send('preview');
    await send('confirm', { fileHash });
  }

  /** Off by default, as for everyone. The answers come from the made-up AI. */
  async useAi(more: object = {}): Promise<void> {
    await this.put('/account/settings', { ...(await this.get<object>('/account/settings')), aiEnabled: true, ...more });
  }

  /** What a first email needs besides what I noticed. */
  async useProfile(more: object = {}): Promise<void> {
    await this.put('/account/settings', {
      ...(await this.get<object>('/account/settings')), postalAddress: '12 Main St\nMapleton, NC 28000', whatWeDo: 'We build simple tools for small shops.', website: 'patandco.example', ...more,
    });
  }

  /** A mailbox at the made-up mail server, and what a first email needs. */
  /** Its own made-up mailbox: the tests run at the same time against one server. */
  private readonly username = `pat-${crypto.randomUUID()}`;

  async useMailbox(more: object = {}): Promise<void> {
    await this.useProfile();
    await this.put('/mailbox', {
      fromName: 'Pat Owner', emailAddress: 'pat@patandco.example', username: this.username, password: 'mailbox secret',
      smtpHost: 'smtp.patandco.example', smtpPort: 465, imapHost: 'imap.patandco.example', imapPort: 993, saveCopy: true, dailyLimit: 20, ...more,
    });
  }

  companyId = async (name: string): Promise<string> =>
    (await this.get<{ items: { id: string }[] }>(`/companies?search=${encodeURIComponent(name)}`)).items[0].id;

  private headers = (): Record<string, string> => (this.token ? { Authorization: `Bearer ${this.token}` } : {});
}

export const test = base.extend<{ watch: Watch; account: Account; newcomer: boolean }>({
  /** test.use({ newcomer: true }): the account has never seen the app, so the introduction and "Getting started" show. */
  newcomer: [false, { option: true }],
  watch: [
    async ({ page }, use) => {
      // Phone and mail apps don't exist here, and other sites are not ours to visit: note the tap, open nothing.
      await page.context().addInitScript(() => {
        // On the way up, after the app: a link the app itself stopped was not opened.
        window.addEventListener('click', (e) => {
          if (e.defaultPrevented) return;
          const link = (e.target as Element).closest?.('a');
          if (link && /^(tel:|mailto:)|^https?:\/\/(?!localhost)/.test(link.href)) {
            e.preventDefault();
            document.documentElement.dataset['opened'] = link.getAttribute('href')!;
          }
        });
      });
      const watch = new Watch(page);
      await use(watch);
      watch.check();
    },
    { auto: true },
  ],
  /** Signed in with a new, empty account. */
  account: async ({ page, newcomer }, use) => {
    const account = await new Account(page.request).register();
    if (!newcomer) await account.notNew();
    await page.context().addInitScript(() => {
      if (!localStorage.getItem('e2e-started')) {
        localStorage.setItem('e2e-started', '1');
        localStorage.setItem('bd-session', '1');
      }
    });
    await use(account);
  },
});

/** The row of a company or person in a list. */
export const row = (page: Page, name: string): Locator =>
  page.getByRole('main').getByRole('listitem').filter({ has: page.getByRole('link', { name, exact: true }) });

export const view = (page: Page, name: string): Locator =>
  page.getByRole('group', { name: 'Show', exact: true }).getByRole('button', { name: new RegExp(`^${name}`) });

/** The number on a view's tab. */
export const expectCount = (page: Page, name: string, count: number): Promise<void> =>
  expect(view(page, name)).toHaveText(new RegExp(`^${name}\\s*${count}$`));

export const openMenu = (page: Page): Promise<void> => page.getByRole('button', { name: 'Your account' }).click();

export const card = (page: Page, name: string): Locator => page.getByRole('region', { name, exact: true });

/** "Tue, Dec 29" for a day this many days after today in the account's zone. */
export function dayLabel(days: number): string {
  const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/New_York' }).format(new Date());
  const date = new Date(Date.parse(`${today}T00:00:00Z`) + days * 86_400_000);
  const year = date.toISOString().slice(0, 4) === today.slice(0, 4) ? {} : ({ year: 'numeric' } as const);
  return new Intl.DateTimeFormat('en-US', { timeZone: 'UTC', weekday: 'short', month: 'short', day: 'numeric', ...year }).format(date);
}

export function isoDay(days: number): string {
  const today = new Intl.DateTimeFormat('en-CA', { timeZone: 'America/New_York' }).format(new Date());
  return new Date(Date.parse(`${today}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10);
}
