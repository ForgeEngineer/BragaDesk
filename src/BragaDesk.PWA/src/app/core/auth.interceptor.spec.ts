import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { Browser } from './browser';

const token = (sub: string, n: number): string => `x.${btoa(JSON.stringify({ sub, n }))}.y`;
const settle = () => new Promise((resolve) => setTimeout(resolve));

class FakeBrowser extends Browser {
  readonly stored = new Map<string, string>([['bd-session', '1']]);
  readonly loaded: string[] = [];
  override get path(): string { return '/companies?tag=x'; }
  reloads = 0;
  override reload(): void { this.reloads++; }
  override load(url: string): void { this.loaded.push(url); }
  override read(key: string): string | null { return this.stored.get(key) ?? null; }
  override write(key: string, value: string | null): void {
    if (value === null) this.stored.delete(key);
    else this.stored.set(key, value);
  }
  override exclusive<T>(_: string, action: () => Promise<T>): Promise<T> { return action(); }
}

describe('authInterceptor', () => {
  let http: HttpClient;
  let server: HttpTestingController;
  let auth: AuthService;
  let browser: FakeBrowser;
  const get = (url: string) => firstValueFrom(http.get<string>(url));
  const unauthorized = { status: 401, statusText: 'Unauthorized' };

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting(),
        { provide: Browser, useClass: FakeBrowser },
      ],
    });
    http = TestBed.inject(HttpClient);
    server = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    browser = TestBed.inject(Browser) as FakeBrowser;
    const started = auth.start();
    await settle();
    const refresh = server.expectOne('/api/v1/auth/refresh');
    expect(refresh.request.headers.get('X-BD-CSRF')).toBe('1');
    expect(refresh.request.headers.has('Authorization')).toBe(false);
    refresh.flush({ accessToken: token('me', 1) });
    await started;
  });

  afterEach(() => server.verify());

  it('sends the token to the API and to nobody else', async () => {
    const calls = [get('/api/v1/companies'), get('/icons/icon.svg'), get('https://elsewhere.example/api/')];
    const api = server.expectOne('/api/v1/companies');
    const file = server.expectOne('/icons/icon.svg');
    const other = server.expectOne('https://elsewhere.example/api/');
    expect(api.request.headers.get('Authorization')).toBe(`Bearer ${token('me', 1)}`);
    expect(file.request.headers.has('Authorization')).toBe(false);
    expect(other.request.headers.has('Authorization')).toBe(false);
    [api, file, other].forEach((r) => r.flush('ok'));
    await Promise.all(calls);
  });

  it('runs one refresh for many 401s and retries each request once with the new token', async () => {
    const urls = ['/api/v1/a', '/api/v1/b', '/api/v1/c'];
    const calls = Promise.all(urls.map(get));
    urls.forEach((url) => server.expectOne(url).flush(null, unauthorized));
    await settle();
    server.expectOne('/api/v1/auth/refresh').flush({ accessToken: token('me', 2) }); // expectOne fails on two
    await settle();
    for (const url of urls) {
      const retry = server.expectOne(url);
      expect(retry.request.headers.get('Authorization')).toBe(`Bearer ${token('me', 2)}`);
      retry.flush(url);
    }
    expect(await calls).toEqual(urls);
  });

  it('does not refresh again for a request that was sent before the last refresh', async () => {
    const [slow, fast] = [get('/api/v1/slow'), get('/api/v1/fast')];
    const slowRequest = server.expectOne('/api/v1/slow');
    server.expectOne('/api/v1/fast').flush(null, unauthorized);
    await settle();
    server.expectOne('/api/v1/auth/refresh').flush({ accessToken: token('me', 2) });
    await settle();
    server.expectOne('/api/v1/fast').flush('fast');
    await fast;
    slowRequest.flush(null, unauthorized);
    await settle();
    server.expectNone('/api/v1/auth/refresh');
    server.expectOne('/api/v1/slow').flush('slow');
    expect(await slow).toBe('slow');
  });

  it('gives up after one retry', async () => {
    const call = get('/api/v1/a').catch((e: HttpErrorResponse) => e.status);
    server.expectOne('/api/v1/a').flush(null, unauthorized);
    await settle();
    server.expectOne('/api/v1/auth/refresh').flush({ accessToken: token('me', 2) });
    await settle();
    server.expectOne('/api/v1/a').flush(null, unauthorized);
    expect(await call).toBe(401);
  });

  it('goes to sign-in, remembering the page, when the session is over', async () => {
    const call = get('/api/v1/a').catch((e: HttpErrorResponse) => e.status);
    server.expectOne('/api/v1/a').flush(null, unauthorized);
    await settle();
    server.expectOne('/api/v1/auth/refresh').flush(null, unauthorized); // a failed refresh is not refreshed
    expect(await call).toBe(401);
    expect(auth.state()).toBe('signedOut');
    expect(auth.token).toBeNull();
    expect(browser.loaded).toEqual(['/sign-in?returnUrl=%2Fcompanies%3Ftag%3Dx']);
  });

  it('stays signed in when the server is only away', async () => {
    const call = get('/api/v1/a').catch((e: HttpErrorResponse) => e.status);
    server.expectOne('/api/v1/a').flush(null, unauthorized);
    await settle();
    server.expectOne('/api/v1/auth/refresh').flush(null, { status: 502, statusText: 'Bad Gateway' });
    expect(await call).toBe(401);
    expect(auth.state()).toBe('signedIn');
    expect(browser.loaded).toEqual([]);
  });

  it('leaves the mark of a refresh for the next page when no answer came, and takes it away after any answer', async () => {
    const mark = () => browser.stored.has('bd-refresh-started');
    expect(mark()).toBe(false); // the refresh of the start was answered
    const renewed = auth.renew(auth.token);
    await settle();
    expect(mark()).toBe(true);
    server.expectOne('/api/v1/auth/refresh').error(new ProgressEvent('abort')); // the page was reloaded meanwhile
    expect(await renewed).toBe(false);
    expect(mark()).toBe(true);

    browser.stored.delete('bd-refresh-started'); // so this one doesn't wait
    const over = auth.renew(auth.token);
    await settle();
    server.expectOne('/api/v1/auth/refresh').flush(null, unauthorized);
    expect(await over).toBe(false);
    expect(mark()).toBe(false);
  });

  it('opens a link without a token, never refreshes for it, and stays on it after signing out', async () => {
    const opened = auth.openInvite('secret').catch((e: HttpErrorResponse) => e.status);
    const call = server.expectOne('/api/v1/auth/invite/open'); // the secret is not in the address
    expect(call.request.body).toEqual({ token: 'secret' });
    expect(call.request.headers.has('Authorization')).toBe(false);
    call.flush(null, { status: 404, statusText: 'Not Found' });
    expect(await opened).toBe(404);
    for (const [ask, url] of [[() => auth.openReset('s'), 'reset/open'], [() => auth.join('s', 'Ana', 'p'), 'invite/accept'], [() => auth.resetPassword('s', 'p'), 'reset']] as const) {
      const refused = ask().catch((e: HttpErrorResponse) => e.status);
      server.expectOne(`/api/v1/auth/${url}`).flush(null, unauthorized);
      expect(await refused).toBe(401); // and no refresh: server.verify()
    }

    const out = auth.signOut(null);
    await settle();
    server.expectOne('/api/v1/auth/logout').flush(null);
    await out;
    expect([auth.state(), browser.reloads, browser.loaded.length]).toEqual(['signedOut', 1, 0]);
  });

  it('passes other errors through without refreshing', async () => {
    const call = get('/api/v1/a').catch((e: HttpErrorResponse) => e.status);
    server.expectOne('/api/v1/a').flush(null, { status: 409, statusText: 'Conflict' });
    expect(await call).toBe(409);
  });
});
