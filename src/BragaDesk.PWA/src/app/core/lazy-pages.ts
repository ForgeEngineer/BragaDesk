import { inject } from '@angular/core';
import { NavigationError, PreloadingStrategy } from '@angular/router';
import { Observable, switchMap, timer } from 'rxjs';
import { LOAD_FAILED } from '../shared/load-failed';
import { Browser } from './browser';
import { ToastService } from './toast.service';

/** The other pages come in the background, once the first one had time to show: moving between them never waits for code. */
export class LoadSoon implements PreloadingStrategy {
  static readonly AFTER_MS = 1500;

  preload = (_: unknown, load: () => Observable<unknown>): Observable<unknown> => timer(LoadSoon.AFTER_MS).pipe(switchMap(load));
}

const TRIED = 'bd-page-reloaded';
const CODE_DID_NOT_COME = /dynamically imported module|Importing a module script failed|error loading dynamically/i;

/**
 * The code of a page did not arrive. Most often the server has a newer version, where that file has another name: loading the
 * page again brings it. Once only, so that a real problem doesn't load it for ever.
 */
export function onNavigationError(error: NavigationError): void {
  if (!CODE_DID_NOT_COME.test(String((error.error as Error | null)?.message))) return;
  const browser = inject(Browser);
  if (browser.readTab(TRIED) !== error.url) {
    browser.writeTab(TRIED, error.url);
    browser.load(error.url);
    return;
  }
  browser.writeTab(TRIED, null);
  inject(ToastService).show(LOAD_FAILED, undefined, { stay: true });
}
