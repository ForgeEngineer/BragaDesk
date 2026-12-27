import { Injectable } from '@angular/core';

/** The few browser things tests need to replace. */
@Injectable({ providedIn: 'root' })
export class Browser {
  /** A full page load: everything in memory (token, lists, open panels) is gone. */
  load(url: string): void {
    location.assign(url);
  }

  /** The same page from the start, with what is after its #. */
  reload(): void {
    location.reload();
  }

  get path(): string {
    return location.pathname + location.search;
  }

  read(key: string): string | null {
    try {
      return localStorage.getItem(key);
    } catch {
      return null;
    }
  }

  write(key: string, value: string | null): void {
    try {
      if (value === null) localStorage.removeItem(key);
      else localStorage.setItem(key, value);
    } catch {
      /* storage blocked: only a convenience is lost */
    }
  }

  /** Text not saved yet: kept for this tab only, and gone when it closes. */
  readTab(key: string): string | null {
    try {
      return sessionStorage.getItem(key);
    } catch {
      return null;
    }
  }

  writeTab(key: string, value: string | null): void {
    try {
      if (value === null) sessionStorage.removeItem(key);
      else sessionStorage.setItem(key, value);
    } catch {
      /* storage blocked: it still lives in memory */
    }
  }

  /** Runs one at a time across every tab of the app. */
  exclusive<T>(name: string, action: () => Promise<T>): Promise<T> {
    return navigator.locks ? navigator.locks.request(name, action) as Promise<T> : action();
  }
}
