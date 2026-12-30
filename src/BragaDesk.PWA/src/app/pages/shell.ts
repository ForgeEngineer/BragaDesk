import { Component, computed, effect, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { filter, map, startWith } from 'rxjs';
import { APP_NAME } from '../app-info';
import { AccountService } from '../core/account.service';
import { AiService } from '../core/ai.service';
import { AuthService } from '../core/auth.service';
import { ConfirmService } from '../core/confirm.service';
import { CaptureService } from '../core/capture.service';
import { EmailButtonService } from '../core/email-button.service';
import { LogService } from '../core/log.service';
import { MessageService } from '../core/message.service';
import { ReplyService } from '../core/reply.service';
import { TaskFormService } from '../core/task-form.service';
import { TodayService } from '../core/today.service';
import { ProblemCard, Skeletons } from '../shared/bits';
import { CapturePanel } from '../shared/capture-panel';
import { CheckMail } from '../shared/check-mail';
import { EmailChoiceWindow } from '../shared/email-choice';
import { Icon, IconName } from '../shared/icon';
import { LoadFailed } from '../shared/load-failed';
import { LogPanel } from '../shared/log-panel';
import { UnknownEmails } from '../shared/unknown-emails';
import { MessagePanel } from '../shared/message-panel';
import { ReplyPanel } from '../shared/reply-panel';
import { Introduction } from '../shared/introduction';
import { TaskForm } from '../shared/task-form';
import { WelcomeService } from '../core/welcome.service';
import { Menu } from '../shared/menu';
import { ThemePicker } from '../shared/theme-picker';

const MENU: { label: string; url: string; icon: IconName; active: RegExp }[] = [
  { label: 'Today', url: '/', icon: 'today', active: /^\/$/ },
  { label: 'Companies', url: '/companies', icon: 'company', active: /^\/companies(\/|$)/ },
  { label: 'People', url: '/people', icon: 'people', active: /^\/people(\/|$)/ },
  { label: 'Deals', url: '/deals', icon: 'deals', active: /^\/deals/ },
  { label: 'Activity', url: '/activity', icon: 'activity', active: /^\/activity/ },
  { label: 'Team', url: '/team', icon: 'team', active: /^\/team(\/|$)/ },
];

/** Everything behind the sign-in: header, menu (left on a desktop, bottom on a phone) and the page. */
@Component({
  selector: 'bd-shell',
  imports: [CapturePanel, CheckMail, EmailChoiceWindow, Icon, Introduction, LoadFailed, LogPanel, Menu, MessagePanel, ProblemCard, ReplyPanel, RouterLink, RouterOutlet, Skeletons, TaskForm, ThemePicker, UnknownEmails],
  template: `
    <a class="skip bd-btn" href="#main" (click)="skip($event)">Skip to the page</a>
    <header>
      <a class="brand" routerLink="/"><img src="icons/icon.svg" alt="" width="30" height="30" /> <span class="name">{{ appName }}</span></a>
      @if (replies.canCheck()) { <bd-check-mail /> }
      <div class="tools">
      @if (account.settings()) { <button type="button" class="bd-btn write" aria-label="Write what happened" (click)="capture.open()"><bd-icon name="edit" /><span>Write what happened</span></button> }
      <bd-theme-picker />
      <bd-menu label="Your account" icon="account">
        @if (account.me(); as me) { <p class="me bd-break"><strong>{{ me.name }}</strong><br /><span class="bd-muted bd-small">{{ me.accountName }}</span></p> }
        <a class="bd-btn" routerLink="/settings">Settings</a>
        <a class="bd-btn" routerLink="/help">Help</a>
        <a class="bd-btn" routerLink="/about">About</a>
        <button type="button" class="bd-btn" (click)="signOut()">Sign out</button>
      </bd-menu></div>
    </header>

    <nav aria-label="Main" [class.lower]="replies.canCheck()">
      @for (item of menu; track item.label) {
        <a [routerLink]="item.url" [attr.aria-current]="item.active.test(path()) ? 'page' : null"><bd-icon [name]="item.icon" [size]="22" /><span>{{ item.label }}</span>
          @if (item.url === '/' && today.count(); as n) { <span class="count">{{ n > 99 ? '99+' : n }}<span class="sr-only"> waiting</span></span> }
          @if (item.url === '/activity' && replies.unseen(); as n) { <span class="count">{{ n > 99 ? '99+' : n }}<span class="sr-only"> new</span></span> }</a>
      }
    </nav>

    <main id="main" tabindex="-1">
      @if (account.settings()) { <bd-unknown-emails /><router-outlet /> }
      @else if (account.problem(); as problem) { <bd-problem [problem]="problem" (retry)="account.load()" /> }
      @else { <bd-skeletons /> }
    </main>
    @defer (when capture.step() !== 'closed'; prefetch on idle) { <bd-capture-panel /> } @error { <bd-load-failed /> }
    @defer (when logs.subject(); prefetch on idle) { <bd-log-panel /> } @error { <bd-load-failed /> }
    @defer (when replies.opened(); prefetch on idle) { <bd-reply-panel /> } @error { <bd-load-failed /> }
    @defer (when messages.subject(); prefetch on idle) { <bd-message-panel /> } @error { <bd-load-failed /> }
    @defer (when emailButton.choice(); prefetch on idle) { <bd-email-choice /> } @error { <bd-load-failed /> }
    @defer (when tasks.about(); prefetch on idle) { @if (tasks.about()) { <bd-task-form /> } } @error { <bd-load-failed /> }
    @defer (when welcome.showsIntroduction()) { @if (welcome.showsIntroduction() && account.settings()) { <bd-introduction /> } }
  `,
  styles: `
    :host { display: block; min-height: calc(100dvh - var(--demo-line, 0px)); }
    header {
      position: sticky; top: var(--demo-line, 0px); z-index: 5; display: flex; align-items: center; justify-content: space-between; gap: var(--space-3);
      min-height: 60px; padding: env(safe-area-inset-top) var(--space-4) 0; background: var(--bg); border-bottom: 1px solid var(--border);
    }
    .brand { display: inline-flex; align-items: center; gap: var(--space-2); min-height: var(--tap); color: var(--text); font-weight: 700; font-size: 18px; text-decoration: none; }
    .me { padding: var(--space-2) var(--space-4); }
    .tools { display: flex; align-items: center; gap: var(--space-1); }
    @media (max-width: 599px) { .write { padding: 0; border-color: transparent; background: transparent; color: var(--accent); } .write span { display: none; } }
    bd-check-mail { margin-left: auto; }
    @media (max-width: 899px) { bd-check-mail { margin-right: calc(var(--space-1) - var(--space-3)); } }
    /* Four buttons need the room: the logo stays, and its name is only read out. */
    @media (max-width: 379px) { .brand:has(+ bd-check-mail) .name { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); } .brand { min-width: var(--tap); } }
    .skip { position: fixed; top: -80px; left: var(--space-2); z-index: 40; }
    .skip:focus { top: var(--space-2); }

    main { max-width: var(--page); padding: var(--space-4); outline: none; }
    nav a { display: flex; align-items: center; color: var(--muted); font-weight: 600; text-decoration: none; }
    nav a[aria-current] { color: var(--accent); }
    nav a { position: relative; }
    .count { min-width: 24px; padding: 1px 7px; border-radius: var(--radius-pill); background: var(--accent); color: var(--on-accent); font-size: 13px; font-weight: 700; text-align: center; }

    @media (max-width: 899px) {
      main { padding-bottom: calc(var(--bottom-nav) + var(--space-6) + env(safe-area-inset-bottom)); }
      nav {
        position: fixed; z-index: 6; inset: auto 0 0; display: flex; background: var(--card);
        border-top: 1px solid var(--border); padding-bottom: env(safe-area-inset-bottom);
      }
      /* As wide as its word needs, and the rest shared equally: six equal parts would be too narrow for "Companies" at 320 px. */
      nav a { flex: 1 0 auto; min-width: var(--tap); flex-direction: column; justify-content: center; gap: 2px; min-height: var(--bottom-nav); font-size: 13px; }
      .count { position: absolute; top: 4px; left: calc(50% + 8px); }
    }
    @media (max-width: 359px) { nav a { padding-inline: 0; font-size: 11px; letter-spacing: -0.01em; } }
    @media (min-width: 900px) {
      :host { padding-left: var(--side-nav); }
      nav { position: fixed; z-index: 6; inset: var(--demo-line, 0px) auto 0 0; width: var(--side-nav); display: grid; align-content: start; gap: var(--space-1); padding: 76px var(--space-3) var(--space-3); border-right: 1px solid var(--border); background: var(--card); }
      nav a { gap: var(--space-3); min-height: 48px; padding: 0 var(--space-3); border-radius: var(--radius-control); }
      .count { margin-left: auto; }
      nav a:hover { background: var(--hover); }
      nav a[aria-current] { background: var(--accent-soft); color: var(--text); }
      header { z-index: 7; border-bottom: 0; justify-content: flex-end; }
      bd-check-mail { position: fixed; left: var(--space-3); top: calc(64px + var(--demo-line, 0px)); width: calc(var(--side-nav) - 2 * var(--space-3)); }
      nav.lower { padding-top: 124px; }
      .brand { position: fixed; left: var(--space-5); top: calc(12px + var(--demo-line, 0px)); }
      main { padding: 0 var(--space-5) var(--space-6); }
    }
  `,
})
export class Shell {
  protected readonly auth = inject(AuthService);
  protected readonly account = inject(AccountService);
  protected readonly today = inject(TodayService);
  protected readonly replies = inject(ReplyService);
  protected readonly emailButton = inject(EmailButtonService);
  protected readonly capture = inject(CaptureService);
  protected readonly logs = inject(LogService);
  protected readonly messages = inject(MessageService);
  protected readonly tasks = inject(TaskFormService);
  protected readonly welcome = inject(WelcomeService);
  private readonly router = inject(Router);
  private readonly confirm = inject(ConfirmService);

  protected readonly appName = APP_NAME;
  protected readonly menu = MENU;
  private readonly url = toSignal(
    this.router.events.pipe(
      filter((e) => e instanceof NavigationEnd),
      map((e) => e.urlAfterRedirects),
      startWith(this.router.url),
    ),
    { requireSync: true },
  );
  protected readonly path = computed(() => this.url().split(/[?#]/)[0]);

  constructor() {
    void this.account.load();
    void inject(AiService).load();
    // A new page: the keyboard and the screen reader start at its top, not at the link that is gone.
    effect(() => this.today.keepCount(this.path() === '/'));
    let shown = this.path();
    effect(() => {
      if (shown === this.path()) return;
      shown = this.path();
      document.getElementById('main')?.focus({ preventScroll: true });
    });
  }

  /** Who only looks around in the demo has no password, so there is no way back in. */
  protected async signOut(): Promise<void> {
    const only = this.account.me()?.demo?.canSignInAgain === false;
    if (only && !(await this.confirm.ask({ title: 'Leave this demo?', text: "You can't come back to these customers. You can start a new demo at any time.", yes: 'Leave', no: 'Stay', danger: false }))) return;
    await this.auth.signOut();
  }

  protected skip(event: Event): void {
    event.preventDefault();
    document.getElementById('main')?.focus();
  }
}
