import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { DemoService } from '../core/demo.service';
import { formatInstant, formatTime } from '../core/dates';
import { ACTIVITY_LABELS, Activity, ActivityType, Direction, EmailText } from '../core/models';
import { ReplyService } from '../core/reply.service';
import { noReplyText, whoDid } from '../core/team';
import { ToastService } from '../core/toast.service';
import { LongText } from './bits';
import { Icon, IconName } from './icon';

const ICONS: Record<ActivityType, IconName> = { 1: 'phone', 2: 'mail', 3: 'meeting', 4: 'note', 5: 'linkedin' };

/** One thing that happened, with a button to delete it for whoever may. */
@Component({
  selector: 'li[bd-activity]',
  imports: [Icon, LongText, RouterLink],
  template: `
    @let a = activity();
    <span class="icon"><bd-icon [name]="icons[a.type]" [size]="18" /></span>
    <div class="what">
      <p class="bd-small bd-muted">
        @if (byTeam(); as text) { <strong class="kind">{{ text }}</strong> · }
        @else if (!notesOnly()) { <strong class="kind">{{ kind() }}</strong> @if (showPerson() && a.personName) { with {{ a.personName }} } · }
        {{ timeOnly() ? time() : when() }}
        @if (a.isImported && links() && !byTeam()) { · from the import }
      </p>
      @if (links()) {
        <p class="links bd-break">
          @if (a.companyId && a.companyName) { <a [routerLink]="['/companies', a.companyId]">{{ a.companyName }}</a> }
          @if (a.personId && a.personName) { <a [routerLink]="['/people', a.personId]">{{ a.personName }}</a> }
          @if (a.dealId && a.dealTitle) { <a [routerLink]="['/deals', a.dealId]">{{ a.dealTitle }}</a> }
        </p>
      }
      <bd-long-text [text]="a.summary" />
      @if (a.subject) { <p class="bd-small bd-break">{{ a.subject }}</p> }
      @if (a.isNoContact) { <p class="bd-small bd-muted">{{ a.direction === inbound ? "Not counted as a reply." : "It came back: they didn't get it." }}</p> }
      @if (a.noReplyNeededUtc) { <p class="bd-small bd-muted bd-break">{{ noReply(account.nameOf(a.noReplyNeededByUserId)) }}</p> }
      @if (a.replyId; as id) { <button type="button" class="bd-btn bd-btn--quiet show" (click)="replies.open(id)">Show message</button> }
      @if (a.emailId) {
        <button type="button" class="bd-btn bd-btn--quiet show" [attr.aria-expanded]="!!message()" [disabled]="loading()" (click)="showMessage(a.emailId)">{{ message() ? 'Hide message' : 'Show message' }}</button>
        @if (message(); as m) {
          <div class="message">
            @if (demo.isOn) { <p class="bd-small"><strong>Demo: nothing was sent.</strong></p> }
            <p class="bd-muted bd-small bd-break">From {{ m.fromName }} ({{ m.fromAddress }})<br />To {{ m.toName }} ({{ m.toAddress }})</p>
            <p class="bd-break text">{{ m.text }}</p>
          </div>
        }
      }
    </div>
    @if (canDelete()) { <button type="button" class="bd-btn bd-btn--quiet bd-btn--icon" [attr.aria-label]="'Delete ' + (byTeam() ? '“' + byTeam() + '”' : kind()) + ', ' + when()" (click)="remove()"><bd-icon name="trash" [size]="18" /></button> }
  `,
  styles: `
    :host { display: flex; gap: var(--space-3); padding: var(--space-3) 0; }
    .icon { display: grid; place-items: center; width: 36px; height: 36px; border-radius: 50%; background: var(--accent-soft); color: var(--accent); flex: none; }
    .what { flex: 1; min-width: 0; }
    .kind { color: var(--text); }
    .links { display: flex; flex-wrap: wrap; gap: 0 var(--space-4); }
    .links a { display: inline-flex; align-items: center; min-height: var(--tap); font-weight: 600; }
    .show { margin-left: calc(-1 * var(--space-3)); }
    .message { display: grid; gap: var(--space-2); padding: var(--space-3); border: 1px solid var(--border); border-radius: var(--radius-control); }
    .text { white-space: pre-wrap; }
    :host > .bd-btn { align-self: flex-start; color: var(--muted); }
  `,
})
export class ActivityItem {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  protected readonly replies = inject(ReplyService);
  protected readonly demo = inject(DemoService);
  protected readonly noReply = noReplyText;
  protected readonly inbound = Direction.Inbound;

  readonly activity = input.required<Activity>();
  /** Links to the company, person and deal it is about. */
  readonly links = input(false);
  readonly showPerson = input(false);
  /** In a list of notes, "Note" says nothing. */
  readonly notesOnly = input(false);
  /** Under a heading that already says the day. */
  readonly timeOnly = input(false);

  /** The email's full text, once asked for. */
  protected readonly message = signal<EmailText | null>(null);
  protected readonly loading = signal(false);

  protected async showMessage(emailId: string): Promise<void> {
    if (this.message()) return this.message.set(null);
    this.loading.set(true);
    try {
      this.message.set(await this.api.emailText(emailId));
    } catch (error) {
      this.toasts.failed(error);
    } finally {
      this.loading.set(false);
    }
  }

  protected readonly icons = ICONS;
  protected readonly when = computed(() => formatInstant(this.activity().occurredUtc, this.account.timeZone(), this.account.today()));
  protected readonly time = computed(() => formatTime(this.activity().occurredUtc, this.account.timeZone()));
  /** In a team: "Ana called Odette". The person is left out where a link already names them. */
  protected readonly byTeam = computed(() => {
    const a = this.activity();
    return this.account.isTeam() || this.account.leftName(a.byUserId) ? whoDid(a, this.account.nameOf(a.byUserId), this.showPerson() ? a.personName : null) : null;
  });
  /** A member deletes only what they wrote themselves. */
  protected readonly canDelete = computed(() => this.account.isManager() || this.activity().byUserId === this.account.me()?.userId);
  protected readonly kind = computed(() => {
    const { type, direction } = this.activity();
    const label = ACTIVITY_LABELS[type];
    if (type === ActivityType.Meeting) return label; // both were there
    return direction === Direction.Outbound ? `${label} from you` : direction === Direction.Inbound ? `${label} from them` : label;
  });

  protected async remove(): Promise<void> {
    const sure = await this.confirm.ask({
      title: `Delete this ${ACTIVITY_LABELS[this.activity().type].toLowerCase()}?`,
      text: 'It disappears from every timeline. A follow-up task made with it stays.',
      yes: 'Delete',
    });
    if (!sure) return;
    try {
      await this.api.deleteActivity(this.activity().id);
    } catch (error) {
      this.toasts.failed(error);
    }
  }
}
