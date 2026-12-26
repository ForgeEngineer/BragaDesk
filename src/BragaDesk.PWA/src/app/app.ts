import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { ThemeService } from './core/theme.service';
import { UpdateService } from './core/update.service';
import { HelpService } from './core/help.service';
import { HelpPanel } from './shared/help';
import { ConfirmDialog, Toasts } from './shared/overlays';

@Component({
  selector: 'app-root',
  imports: [ConfirmDialog, HelpPanel, RouterOutlet, Toasts],
  template: `
    @if (auth.state() === 'unreachable') {
      <main class="away" role="alert">
        <h1>Can't reach the server</h1>
        <p>Check that it is running, then try again.</p>
        <button type="button" class="bd-btn bd-btn--main" (click)="reload()">Try again</button>
      </main>
    } @else { <router-outlet /> }
    <bd-confirm />
    @if (help.view()) { <bd-help-panel /> }
    <bd-toasts />
  `,
  styles: `.away { display: grid; gap: var(--space-4); justify-items: center; align-content: center; min-height: 100dvh; padding: var(--space-4); text-align: center; }`,
})
export class App {
  protected readonly auth = inject(AuthService);
  protected readonly help = inject(HelpService);

  constructor() {
    inject(ThemeService);
    inject(UpdateService).start();
  }

  protected reload(): void {
    location.reload();
  }
}
