import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { ago } from '../core/dates';
import { DemoService } from '../core/demo.service';
import { EmailService } from '../core/email.service';
import { ReplyService } from '../core/reply.service';

const STALE_MS = 6 * 60_000;

/** "Last checked 2 minutes ago", at the top of Today and Activity. The button for it is in the menu (check-mail.ts). */
@Component({
  selector: 'bd-check-line',
  imports: [RouterLink],
  template: `
    @if (!demo.isOn && emails.mailbox(); as box) {
      @if (box.readsReplies) {
        <p class="bd-small bd-muted">{{ replies.checking() ? 'Looking for new replies…' : text() }}</p>
      } @else {
        <p class="bd-small bd-muted">{{ emails.connected() ? 'Replies are not checked yet.' : 'Your mailbox is not connected, so replies are not shown here.' }}</p>
        <a class="bd-btn bd-btn--quiet" routerLink="/settings" fragment="email">Set it up</a>
      }
    }
  `,
  styles: `
    :host:empty { display: none; }
    :host { display: flex; flex-wrap: wrap; align-items: center; gap: 0 var(--space-1); min-height: var(--tap); }
    .bd-btn { padding: 0 var(--space-2); font-size: 14px; }
  `,
})
export class CheckLine {
  private readonly account = inject(AccountService);
  protected readonly emails = inject(EmailService);
  /** A pretend mailbox gets no replies, so there is nothing to look for. */
  protected readonly demo = inject(DemoService);
  protected readonly replies = inject(ReplyService);
  private readonly now = signal(Date.now());

  protected readonly text = computed(() => {
    const box = this.emails.mailbox();
    if (box?.checkProblem) return "The last check didn't work.";
    return box?.lastCheckedUtc ? `Last checked ${ago(box.lastCheckedUtc, this.now(), this.account.timeZone(), this.account.today())}` : 'Not checked yet';
  });

  constructor() {
    // The server checks by itself every few minutes; the page only hears of it by asking.
    let asked = Date.now();
    const timer = setInterval(() => {
      this.now.set(Date.now());
      const last = Date.parse(this.emails.mailbox()?.lastCheckedUtc ?? '') || 0;
      if (document.hidden || !this.emails.mailbox()?.readsReplies || Date.now() - last < STALE_MS || Date.now() - asked < 60_000) return;
      asked = Date.now();
      void this.emails.load();
    }, 20_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }
}
