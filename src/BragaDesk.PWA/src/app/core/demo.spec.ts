import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { demoFirstPage, demoOnly, signedInGuard } from './auth.guards';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { Browser } from './browser';
import { DEMO_ENDED, DemoService } from './demo.service';

const settle = () => new Promise((resolve) => setTimeout(resolve));
const inDays = (days: number): string => new Date(Date.now() + days * 86_400_000).toISOString();

class FakeBrowser extends Browser {
  readonly stored = new Map<string, string>();
  readonly loaded: string[] = [];
  override get path(): string { return '/companies'; }
  override reload(): void { /* nothing to load */ }
  override load(url: string): void { this.loaded.push(url); }
  override read(key: string): string | null { return this.stored.get(key) ?? null; }
  override write(key: string, value: string | null): void {
    if (value === null) this.stored.delete(key);
    else this.stored.set(key, value);
  }
  override exclusive<T>(_: string, action: () => Promise<T>): Promise<T> { return action(); }
}

describe('the public demo', () => {
  /** What stays in the browser when a page is loaded again. */
  let kept = new Map<string, string>();
  let browser: FakeBrowser;
  let server: HttpTestingController;

  const open = (isDemo = true): void => {
    TestBed.resetTestingModule();
    document.querySelector('meta[name="bd-demo"]')?.remove();
    if (isDemo) {
      const meta = Object.assign(document.createElement('meta'), { name: 'bd-demo', content: '{"lookAroundHours":24,"accountDays":7}' });
      document.head.append(meta);
    }
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(), provideRouter([]), { provide: Browser, useClass: FakeBrowser }],
    });
    browser = TestBed.inject(Browser) as FakeBrowser;
    kept.forEach((value, key) => browser.stored.set(key, value));
    kept = browser.stored;
    server = TestBed.inject(HttpTestingController);
  };
  const demo = () => TestBed.inject(DemoService);
  const refused = (code: string) => server.expectOne('/api/v1/auth/refresh').flush({ code }, { status: 401, statusText: 'Unauthorized' });
  const where = async (answer: Promise<unknown>): Promise<unknown> => {
    const result = await answer;
    return result instanceof UrlTree ? TestBed.inject(Router).serializeUrl(result) : result;
  };
  const openPrivate = () => where(TestBed.runInInjectionContext(() => signedInGuard({} as ActivatedRouteSnapshot, { url: '/companies' } as RouterStateSnapshot)) as Promise<unknown>);
  const openFirst = () => where(TestBed.runInInjectionContext(() => demoFirstPage({}, [], {} as never)) as Promise<unknown>);

  beforeEach(() => (kept = new Map()));
  afterEach(() => {
    server.verify();
    document.querySelector('meta[name="bd-demo"]')?.remove();
  });

  it('does not exist without the numbers of the server', async () => {
    open(false);
    expect(demo().isOn).toBe(false);
    expect(TestBed.runInInjectionContext(() => demoOnly({}, [], {} as never))).toBe(false);
    expect(await openFirst()).toBe(false);
    expect(await openPrivate()).toBe('/sign-in?returnUrl=%2Fcompanies');
    demo().refused(DEMO_ENDED);
    expect(demo().wasOver()).toBe(false);
  });

  it('knows its numbers, and shows the first page to somebody signed out', async () => {
    open();
    expect(demo().numbers).toEqual({ lookAroundHours: 24, accountDays: 7 });
    expect(await openFirst()).toBe(true);
    expect(await openPrivate()).toBe('/sign-in?returnUrl=%2Fcompanies');
  });

  it('starts with one request, with the header against forged ones and the time zone', async () => {
    open();
    const start = TestBed.inject(AuthService).lookAround();
    const { request } = server.expectOne('/api/v1/demo/look-around');
    expect(request.headers.get('X-BD-CSRF')).toBe('1');
    expect(request.body).toEqual({ timeZoneId: Intl.DateTimeFormat().resolvedOptions().timeZone });
    server.expectNone('/api/v1/auth/refresh');
    void start.catch(() => undefined);
  });

  it('says that it is over when the server says so, also on the pages opened after it', async () => {
    open();
    browser.write('bd-session', '1');
    demo().remember({ endsUtc: inDays(5), hasSampleData: true, canSignInAgain: true });
    const answer = openPrivate();
    await settle();
    refused(DEMO_ENDED);
    expect(await answer).toBe('/demo-over');

    // The page that heard it may be left at that moment. The next one makes no request, and still knows.
    open();
    expect(await openPrivate()).toBe('/demo-over');
    // The first page is the way to start again.
    expect(await openFirst()).toBe(true);
    demo().remember({ endsUtc: inDays(1), hasSampleData: true, canSignInAgain: false });
    expect(demo().wasOver()).toBe(false);
    demo().remember({ endsUtc: inDays(-1), hasSampleData: true, canSignInAgain: true });
    expect(demo().wasOver()).toBe(true);
  });

  it.each([
    ['only looked around: there is no other way in', { endsUtc: inDays(1), hasSampleData: true, canSignInAgain: false }, true],
    ['an account whose time has passed', { endsUtc: inDays(-1), hasSampleData: true, canSignInAgain: true }, true],
    ['an account that is still there: they can sign in again', { endsUtc: inDays(1), hasSampleData: true, canSignInAgain: true }, false],
  ])('a session that is only refused: %s', async (_, last, isOver) => {
    open();
    browser.write('bd-session', '1');
    demo().remember(last);
    const answer = openFirst();
    await settle();
    refused('auth.invalid_refresh_token');
    expect(await answer).toBe(isOver ? '/demo-over' : true);
  });

  it('forgets the account when somebody signs out', () => {
    open();
    demo().remember({ endsUtc: inDays(-1), hasSampleData: true, canSignInAgain: true });
    demo().forget();
    demo().refused('auth.invalid_refresh_token');
    expect(demo().isOver()).toBe(false);
  });
});
