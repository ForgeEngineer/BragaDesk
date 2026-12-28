import { DOCUMENT, Injectable, inject, signal } from '@angular/core';
import { Browser } from './browser';
import { Demo } from './models';

/** How long the accounts of the demo live. The server says it, together with the page. */
export interface DemoNumbers {
  lookAroundHours: number;
  accountDays: number;
}

/** The account that was last used here: when it ends, and whether one can sign in to it again. Not a secret. */
const LAST = 'bd-demo';
export const DEMO_ENDED = 'auth.demo_ended';
export const DEMO_FULL = 'demo_full';

/** Whether this is the public demo. Known at once, from the page the server sent; everywhere else `isOn` is false. */
@Injectable({ providedIn: 'root' })
export class DemoService {
  private readonly browser = inject(Browser);
  readonly numbers = read(inject(DOCUMENT));
  readonly isOn = !!this.numbers;
  /** The session that was here can't go on, because the time of its account is over. */
  readonly isOver = signal(false);

  remember(demo: Demo | null | undefined): void {
    if (demo) this.browser.write(LAST, JSON.stringify(demo));
  }

  /** Signed out on purpose. */
  forget(): void {
    if (this.isOn) this.browser.write(LAST, null);
  }

  /** The server refused the session. An account without a password that is refused is gone: there is no other way in. */
  refused(code: string): void {
    if (!this.isOn) return;
    const last = this.last();
    this.isOver.set(code === DEMO_ENDED || (!!last && (!last.canSignInAgain || Date.parse(last.endsUtc) <= Date.now())));
    // Kept, because a page that is being left may be the one that hears it.
    if (this.isOver() && last) this.browser.write(LAST, JSON.stringify({ ...last, over: true }));
  }

  /** For somebody signed out: the last account here is over. */
  wasOver(): boolean {
    const last = this.isOn ? this.last() : null;
    return this.isOver() || (!!last && (!!last.over || Date.parse(last.endsUtc) <= Date.now()));
  }

  private last(): (Demo & { over?: boolean }) | null {
    try {
      return JSON.parse(this.browser.read(LAST) ?? 'null');
    } catch {
      return null;
    }
  }
}

function read(document: Document): DemoNumbers | null {
  try {
    return JSON.parse(document.querySelector('meta[name="bd-demo"]')?.getAttribute('content') ?? 'null');
  } catch {
    return null;
  }
}
