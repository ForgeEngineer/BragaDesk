import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { Browser } from './browser';
import { DemoService } from './demo.service';
import { OpenInvite, OpenReset, Registration } from './models';
import { isUnreachable, toProblem } from './problem';

export type AuthState = 'starting' | 'signedOut' | 'signedIn' | 'unreachable';

type Message = { type: 'signed-out' } | { type: 'signed-in'; userId: string };

const AUTH = '/api/v1/auth';
const DEMO = '/api/v1/demo';
const CSRF = { 'X-BD-CSRF': '1' };

/** Not a secret: only says a refresh cookie probably exists, so a signed-out visit makes no doomed request. */
const SESSION_HINT = 'bd-session';
/** What was typed in "What happened?" and not saved yet. Signing out removes it; a session that merely ended does not. */
export const UNSAVED_TEXT = 'bd-unsaved-text';
/** The email that is being sent, until its outcome is known. Removed in the same way. */
export const UNSENT_EMAIL = 'bd-unsent-email';
const REFRESH_STARTED = 'bd-refresh-started';
const INTERRUPTED_WAIT_MS = 1500;

/**
 * The session. The access token lives in memory only; the refresh token is an HttpOnly cookie this code never sees.
 *
 * The server treats a refresh token used twice as stolen and signs the user out everywhere, so refreshes must never
 * overlap: one at a time in this tab (`refreshing`), one at a time across tabs (a browser lock), and a page that was
 * reloaded in the middle of one waits for it to land first.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly browser = inject(Browser);
  private readonly demo = inject(DemoService);
  private readonly channel = typeof BroadcastChannel === 'undefined' ? null : new BroadcastChannel('bd-auth');
  private refreshing: Promise<boolean> | null = null;
  private starting: Promise<void> | null = null;
  private accessToken: string | null = null;

  readonly state = signal<AuthState>('starting');
  /** With 'unreachable': the server answers, but its database has to be updated first. What it says about that. */
  readonly updating = signal('');

  constructor() {
    this.channel?.addEventListener('message', (e: MessageEvent<Message>) => this.onMessage(e.data));
  }

  get token(): string | null {
    return this.accessToken;
  }

  /** One silent refresh when the app opens. Safe to call from every guard. */
  start(): Promise<void> {
    return (this.starting ??= this.resume());
  }


  registration(): Promise<Registration> {
    return firstValueFrom(this.http.get<Registration>(`${AUTH}/registration`));
  }

  signIn(email: string, password: string): Promise<void> {
    return this.begin(`${AUTH}/login`, { email, password });
  }

  register(input: { name: string; accountName: string; email: string; password: string }): Promise<void> {
    return this.begin(`${AUTH}/register`, input);
  }

  // The two ways into the public demo.
  lookAround = (): Promise<void> => this.begin(`${DEMO}/look-around`, { timeZoneId: timeZone() });
  registerInDemo = (input: { name: string; accountName: string; email: string; password: string; withSampleData: boolean }): Promise<void> =>
    this.begin(`${DEMO}/register`, { ...input, timeZoneId: timeZone() });

  // Links a manager made. The token goes only into the body, never into an address that a server could write down.
  openInvite = (token: string): Promise<OpenInvite> => firstValueFrom(this.http.post<OpenInvite>(`${AUTH}/invite/open`, { token }));
  openReset = (token: string): Promise<OpenReset> => firstValueFrom(this.http.post<OpenReset>(`${AUTH}/reset/open`, { token }));
  join = (token: string, name: string, password: string): Promise<void> => this.begin(`${AUTH}/invite/accept`, { token, name, password });
  resetPassword = (token: string, password: string): Promise<void> => this.begin(`${AUTH}/reset`, { token, password });

  /**
   * Changes the password. The server ends every session of this user and starts a new one here, so the refresh cookie is
   * replaced: that must not overlap with a refresh in another tab, hence the same lock. The token is renewed first,
   * because a 401 in the middle could not be renewed while the lock is held.
   */
  async changePassword(currentPassword: string, newPassword: string): Promise<void> {
    if (!(await this.refresh())) return this.leave('/sign-in');
    await this.browser.exclusive('bd-refresh', async () => {
      this.browser.write(REFRESH_STARTED, String(Date.now()));
      try {
        const response = await firstValueFrom(
          this.http.post<{ accessToken: string }>(`${AUTH}/change-password`, { currentPassword, newPassword }, { keepalive: true }),
        );
        this.accessToken = response.accessToken;
        this.browser.write(REFRESH_STARTED, null);
      } catch (error) {
        this.answered(error);
        throw error;
      }
    });
  }

  /** Where somebody signed out is: the first page of the demo, else the sign-in. */
  private get outside(): string {
    return this.demo.isOn ? '/' : '/sign-in';
  }

  /** Also signs out every other tab. `then`: where this one goes; without it, it stays on this very page, loaded again. */
  async signOut(then: string | null = this.outside): Promise<void> {
    await this.browser.exclusive('bd-refresh', async () => {
      try {
        await firstValueFrom(this.http.post(`${AUTH}/logout`, null, { headers: CSRF }));
      } catch {
        /* the server is away: this browser still forgets the session */
      }
    });
    this.channel?.postMessage({ type: 'signed-out' } satisfies Message);
    this.demo.forget();
    this.forgetTexts();
    this.leave(then);
  }

  /**
   * Called when a request sent with `usedToken` got a 401. Many can call at once: only one refresh runs, and a request
   * that was simply sent before the last refresh just gets the new token.
   */
  async renew(usedToken: string | null): Promise<boolean> {
    if (this.accessToken && this.accessToken !== usedToken) return true;
    try {
      if (await this.refresh()) return true;
    } catch {
      return false; // no answer from the server: still signed in, the caller shows its own error
    }
    this.leave(this.demo.isOver() ? '/demo-over' : `/sign-in?returnUrl=${encodeURIComponent(this.browser.path)}`);
    return false;
  }

  private async resume(): Promise<void> {
    if (!this.browser.read(SESSION_HINT)) {
      this.state.set('signedOut');
      return;
    }
    try {
      const ok = await this.refresh();
      if (!ok) this.browser.write(SESSION_HINT, null);
      this.state.set(ok ? 'signedIn' : 'signedOut');
    } catch (error) {
      const problem = toProblem(error);
      this.updating.set(problem.code.startsWith('database_') ? problem.message : '');
      this.state.set('unreachable');
    }
  }

  private async begin(url: string, body: unknown): Promise<void> {
    const response = await firstValueFrom(this.http.post<{ accessToken: string }>(url, body, url.startsWith(DEMO) ? { headers: CSRF } : {}));
    this.accessToken = response.accessToken;
    this.browser.write(SESSION_HINT, '1');
    this.state.set('signedIn');
    this.channel?.postMessage({ type: 'signed-in', userId: userIdOf(response.accessToken) } satisfies Message);
  }

  /** True with a new token, false when the session is over; throws when the server gave no usable answer. */
  private refresh(): Promise<boolean> {
    return (this.refreshing ??= this.browser
      .exclusive('bd-refresh', () => this.callRefresh())
      .finally(() => (this.refreshing = null)));
  }

  private async callRefresh(): Promise<boolean> {
    const interrupted = Number(this.browser.read(REFRESH_STARTED) ?? 0);
    const wait = interrupted + INTERRUPTED_WAIT_MS - Date.now();
    if (wait > 0 && wait <= INTERRUPTED_WAIT_MS) await new Promise((resolve) => setTimeout(resolve, wait));

    this.browser.write(REFRESH_STARTED, String(Date.now()));
    try {
      // keepalive: the answer (and its new cookie) still arrives if the page is reloaded meanwhile.
      const response = await firstValueFrom(
        this.http.post<{ accessToken: string }>(`${AUTH}/refresh`, null, { headers: CSRF, keepalive: true }),
      );
      const before = this.accessToken;
      if (before && userIdOf(before) !== userIdOf(response.accessToken)) this.browser.load('/');
      this.accessToken = response.accessToken;
      this.browser.write(REFRESH_STARTED, null);
      return true;
    } catch (error) {
      this.answered(error);
      if (error instanceof HttpErrorResponse && !isUnreachable(error) && (error.status === 401 || error.status === 403)) {
        this.accessToken = null;
        this.demo.refused(toProblem(error).code);
        return false;
      }
      throw error;
    }
  }

  /**
   * The mark of a refresh on its way goes only when the server answered. A page that is being left has its request aborted, and
   * this may still run then: the server may be changing the cookie at this moment, and the next page has to wait for it.
   */
  private answered(error: unknown): void {
    if (!isUnreachable(error)) this.browser.write(REFRESH_STARTED, null);
  }

  private onMessage(message: Message): void {
    if (message.type === 'signed-out') {
      this.forgetTexts();
      if (this.state() !== 'signedOut') this.leave(this.outside);
    } else if (!this.accessToken || userIdOf(this.accessToken) !== message.userId) {
      if (this.accessToken) this.browser.load('/');
      else this.browser.reload();
    }
  }

  private forgetTexts(): void {
    this.browser.writeTab(UNSAVED_TEXT, null);
    this.browser.writeTab(UNSENT_EMAIL, null);
  }

  private leave(url: string | null): void {
    this.accessToken = null;
    this.browser.write(SESSION_HINT, null);
    this.state.set('signedOut');
    if (url) this.browser.load(url);
    else this.browser.reload();
  }
}

/** Of this browser: a new account of the demo starts with it, so that "this morning" is the visitor's morning. */
const timeZone = (): string => Intl.DateTimeFormat().resolvedOptions().timeZone;

function userIdOf(jwt: string): string {
  try {
    return JSON.parse(atob(jwt.split('.')[1].replace(/-/g, '+').replace(/_/g, '/'))).sub ?? '';
  } catch {
    return '';
  }
}
