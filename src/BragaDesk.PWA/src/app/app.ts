import { Component, inject, signal } from '@angular/core';
import { NavigationCancel, NavigationCancellationCode, NavigationEnd, NavigationError, Router, RouterOutlet } from '@angular/router';
import { filter, take } from 'rxjs';
import { AuthService } from './core/auth.service';
import { DemoService } from './core/demo.service';
import { ThemeService } from './core/theme.service';
import { UpdateService } from './core/update.service';
import { HelpService } from './core/help.service';
import { HelpPanel } from './shared/help';
import { DemoLine } from './shared/demo-line';
import { ConfirmDialog, Toasts } from './shared/overlays';

const SLOW_AFTER_MS = 4000;

@Component({
  selector: 'app-root',
  imports: [ConfirmDialog, DemoLine, HelpPanel, RouterOutlet, Toasts],
  template: `
    @if (demo.isOn) { <bd-demo-line /> }
    @if (auth.state() === 'unreachable') {
      <main class="away" role="alert">
        @if (auth.updating(); as message) { <h1>The app is being updated</h1><p class="bd-break">{{ message }}</p> }
        @else { <h1>Can't reach the server</h1><p>Check your internet connection. If the app runs on your own computer, check that it is running. Then try again.</p> }
        <button type="button" class="bd-btn bd-btn--main" (click)="reload()">Try again</button>
      </main>
    } @else {
      @if (!opened()) {
        <div class="bd-opening" role="status"><img src="icons/icon.svg" alt="" width="56" height="56" /><p>{{ slow() ? 'The server was asleep and is starting. This can take up to a minute.' : 'Opening…' }}</p></div>
      }
      <router-outlet />
    }
    <bd-confirm />
    @if (help.view()) { <bd-help-panel /> }
    <bd-toasts />
  `,
  styles: `.away p { max-width: 60ch; }
    .away { display: grid; gap: var(--space-4); justify-items: center; align-content: center; min-height: calc(100dvh - var(--demo-line, 0px)); padding: var(--space-4); text-align: center; }`,
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly help = inject(HelpService);
  protected readonly demo = inject(DemoService);
  /** The first page is there. Before, a server that sleeps may need a while to answer who is signed in. */
  protected readonly opened = signal(false);
  protected readonly slow = signal(false);

  constructor() {
    const waiting = setTimeout(() => this.slow.set(true), SLOW_AFTER_MS);
    inject(Router).events.pipe(filter((e) => e instanceof NavigationEnd || e instanceof NavigationError || (e instanceof NavigationCancel && e.code !== NavigationCancellationCode.Redirect && e.code !== NavigationCancellationCode.SupersededByNewNavigation)), take(1)).subscribe(() => {
      clearTimeout(waiting);
      this.opened.set(true);
    });
    inject(ThemeService);
    inject(UpdateService).start();
  }

  protected reload(): void {
    location.reload();
  }
}
