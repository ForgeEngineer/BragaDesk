import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { live } from '../core/live';
import { GettingStarted } from '../core/models';
import { HelpService } from '../core/help.service';
import { ToastService } from '../core/toast.service';
import { WelcomeService } from '../core/welcome.service';
import { CompanyForm } from './forms';
import { Icon } from './icon';

interface Step {
  key: keyof GettingStarted;
  title: string;
  why: string;
  button: string;
  /** Where it opens: a place in Settings, or a page. */
  url?: string;
  fragment?: string;
}

const STEPS: readonly Step[] = [
  { key: 'address', title: 'Your business name and address', why: 'Your address goes under every email you send. Without it, no email can go out.', button: 'Open Settings', url: '/settings', fragment: 'postalAddress' },
  { key: 'mailbox', title: 'Connect your mailbox', why: 'Then you send emails from here and see the replies here.', button: 'Connect', url: '/settings', fragment: 'email' },
  { key: 'template', title: 'Check your first email template', why: 'A template is a message you write once and use again. Open one, change what you like and press Save.', button: 'Open templates', url: '/settings', fragment: 'templates' },
  { key: 'company', title: 'Add or import a company', why: 'Somebody you sell to, or would like to.', button: 'Add a company' },
  { key: 'contact', title: 'Contact someone', why: 'Open a company, then call or write. The app remembers it and tells you when to try again.', button: 'Open Companies', url: '/companies' },
];

/** The first steps, on Today. Ticked by what was really done, never by clicking; gone when finished or hidden. */
@Component({
  selector: 'bd-getting-started',
  imports: [CompanyForm, Icon, RouterLink],
  template: `
    @if (steps.data(); as done) {
      @if (!finished()) {
        <section class="bd-card" aria-labelledby="getting-started">
          <div class="bd-card__head"><h2 id="getting-started">Getting started</h2><button type="button" class="bd-btn bd-btn--quiet" (click)="welcome.hideGettingStarted()">Hide this</button></div>
          <p class="bd-muted">{{ count() }} of {{ all().length }} done. Each one is ticked by itself once you have done it.</p>
          <ol class="bd-divided">
            @for (s of all(); track s.key) {
              <li [class.done]="done[s.key]">
                <span class="tick">@if (done[s.key]) { <bd-icon name="check" [size]="18" /> }</span>
                <div class="what"><p><strong>{{ s.key === 'company' && !account.isManager() ? 'Add a company' : s.title }}</strong>@if (done[s.key]) { <span class="sr-only"> (done)</span> }</p>@if (!done[s.key]) { <p class="bd-muted bd-small">{{ s.why }}</p> }</div>
                @if (!done[s.key]) {
                  <div class="bd-actions">
                    @if (s.url) { <a class="bd-btn" [routerLink]="s.url" [fragment]="s.fragment">{{ s.button }}</a> }
                    @else {
                      <button type="button" class="bd-btn" (click)="adding.set(true)">{{ s.button }}</button>
                      @if (account.isManager()) { <button type="button" class="bd-btn bd-btn--quiet" (click)="help.open({ kind: 'topic', key: 'importing' })">How to import a list</button> }
                    }
                  </div>
                }
              </li>
            }
          </ol>
        </section>
      }
    }
    @if (adding()) { <bd-company-form (saved)="adding.set(false); toasts.show($event.name + ' added.')" (closed)="adding.set(false)" /> }
  `,
  styles: `
    ol { margin: 0; padding: 0; list-style: none; }
    li { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2) var(--space-3); padding: var(--space-3) 0; }
    .tick { display: grid; place-items: center; width: 28px; height: 28px; border: 2px solid var(--field-border); border-radius: 50%; flex: none; }
    .done .tick { border-color: var(--accent); background: var(--accent); color: var(--on-accent); }
    .what { flex: 1 1 260px; min-width: 0; }
    @media (max-width: 599px) { .what { flex-basis: calc(100% - 48px); } .bd-actions { padding-left: 40px; } }
  `,
})
export class GettingStartedList {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  protected readonly welcome = inject(WelcomeService);
  protected readonly help = inject(HelpService);
  protected readonly toasts = inject(ToastService);
  /** Only what this user can do themselves. */
  protected readonly all = computed(() => STEPS.filter((s) => s.key !== 'address' || this.account.isManager()));
  protected readonly adding = signal(false);
  protected readonly steps = live(() => 'getting started', () => this.api.gettingStarted());
  protected readonly count = computed(() => this.all().filter((s) => this.steps.data()?.[s.key]).length);
  protected readonly finished = computed(() => this.count() === this.all().length);

  constructor() {
    effect(() => {
      if (!this.finished()) return;
      untracked(() => {
        this.toasts.show("You're all set up. Getting started is done.");
        void this.welcome.hideGettingStarted();
      });
    });
  }
}
