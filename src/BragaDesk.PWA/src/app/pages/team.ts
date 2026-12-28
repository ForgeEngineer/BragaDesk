import { Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { APP_NAME } from '../app-info';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { formatInstant } from '../core/dates';
import { DemoService } from '../core/demo.service';
import { FormState } from '../core/form-state';
import { mailtoLink } from '../core/links';
import { live } from '../core/live';
import { Invite, ROLE_LABELS, Role, TeamPerson } from '../core/models';
import { ToastService } from '../core/toast.service';
import { ProblemCard, Skeletons } from '../shared/bits';
import { Hint, PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';
import { Menu } from '../shared/menu';
import { Modal } from '../shared/modal';
import { TeamWorkView } from '../shared/team-work';

/** A link that was just made. It is in this window only, and nowhere else in the app. */
export interface MadeLink {
  kind: 'invite' | 'reset';
  email: string;
  expiresUtc: string;
  token: string;
}

const LOOK_AGAIN_MS = 60_000;
const count = (n: number, one: string, many: string): string => `${n} ${n === 1 ? one : many}`;

@Component({
  selector: 'bd-invite-form',
  imports: [FormsModule, Hint, Modal],
  template: `
    <bd-modal #window heading="Invite somebody" help="invite" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <label class="bd-field"><span>Their email <span class="bd-req">(required)</span></span>
          <input class="bd-input" type="email" name="email" autocomplete="off" [attr.aria-invalid]="!!form.errors()['email']" [(ngModel)]="email" />
          <span class="bd-muted bd-small">They will sign in with it.</span>
          @if (form.errors()['email']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <div class="bd-field"><span class="bd-label"><label for="invite-role">Role</label><bd-hint about="role" /></span>
          <select class="bd-input" id="invite-role" name="role" [(ngModel)]="role"><option value="Member">Member</option><option value="Owner">Manager</option></select></div>
        <p>You get a link to give them. Nothing is sent by itself.</p>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Make the link</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class InviteForm {
  private readonly api = inject(Api);
  protected readonly form = new FormState();
  readonly made = output<MadeLink>();
  readonly closed = output<void>();
  protected readonly email = signal('');
  protected readonly role = signal<Role>('Member');

  protected async save(): Promise<void> {
    if (!this.email().trim()) return this.form.refuse({ email: 'Write their email.' });
    await this.form.run(async () => {
      const { invite, token } = await this.api.invite(this.email().trim(), this.role());
      this.made.emit({ kind: 'invite', email: invite.email, expiresUtc: invite.expiresUtc, token });
    });
  }
}

/** The link, shown this once: copy it, or open an email with it in the user's own mail app. The app sends nothing. */
@Component({
  selector: 'bd-link-window',
  imports: [Modal],
  template: `
    <bd-modal heading="Give them this link" help="team-link" [asks]="false" (closed)="closed.emit()">
      <p class="bd-break">This link is for <strong>{{ link().email }}</strong>. {{ link().kind === 'invite' ? 'They write their name, choose a password and are on your team.' : 'They choose a new password with it.' }} Give it to nobody else.</p>
      <label class="bd-field"><span>Link</span><input #field class="bd-input" name="link" readonly [value]="address()" (focus)="field.select()" /></label>
      <div class="bd-actions">
        <button type="button" class="bd-btn bd-btn--main" (click)="copy(field)">Copy link</button>
        @if (!demo.isOn) { <a class="bd-btn" [href]="mail()">Open in my email app</a> }
      </div>
      @if (problem(); as text) { <p class="bd-error" role="alert">{{ text }}</p> }
      <p class="bd-small">It works once, until {{ until() }}. You see it only now. If you lose it, make a new one.</p>
      @if (onlyHere) { <p class="bd-small bd-urgent">This link opens only on this computer, because the app runs only here. For other computers, the app has to be on a server that everybody can reach.</p> }
      <div class="bd-actions bd-actions--end bd-dialog__foot"><button type="button" class="bd-btn" (click)="closed.emit()">I have it</button></div>
    </bd-modal>
  `,
})
export class LinkWindow {
  protected readonly demo = inject(DemoService);
  private readonly account = inject(AccountService);
  private readonly toasts = inject(ToastService);
  readonly link = input.required<MadeLink>();
  readonly closed = output<void>();
  protected readonly problem = signal('');
  protected readonly onlyHere = /^(localhost|127\.|\[?::1)/.test(location.hostname);

  // After the #, so no server ever sees or writes down the part that makes it work.
  protected readonly address = computed(() => `${location.origin}/${this.link().kind === 'invite' ? 'join' : 'reset'}#${this.link().token}`);
  protected readonly until = computed(() => formatInstant(this.link().expiresUtc, this.account.timeZone(), this.account.today()));
  protected readonly mail = computed(() => {
    const me = this.account.me()!;
    const [subject, what] = this.link().kind === 'invite'
      ? [`Your invite to ${me.accountName}`, `I'd like you to work with me in ${APP_NAME}, where we keep our customers at ${me.accountName}. Open this link, write your name and choose a password:`]
      : [`A new password for ${APP_NAME}`, `Open this link and choose a new password for ${APP_NAME}:`];
    return mailtoLink(this.link().email, subject, `Hello,\n\n${what}\n\n${this.address()}\n\nIt works once, until ${this.until()}. Please give it to nobody else.\n\n${me.name}`);
  });

  protected async copy(field: HTMLInputElement): Promise<void> {
    this.problem.set('');
    try {
      await navigator.clipboard.writeText(this.address());
      this.toasts.show('Link copied.');
    } catch {
      field.focus();
      this.problem.set("The link couldn't be copied. It is selected now: copy it yourself.");
    }
  }
}

@Component({
  selector: 'bd-remove-form',
  imports: [FormsModule, Modal],
  template: `
    <bd-modal #window [heading]="'Remove ' + person().name + ' from the team?'" help="remove-from-team" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <p>They are signed out at once and can't come in any more. Their mailbox is disconnected. What they did stays, with their name. You can bring them back later.</p>
        @if (has(); as text) {
          <p class="bd-break">{{ person().name }} has {{ text }}.</p>
          <label class="bd-field"><span>Who gets them <span class="bd-req">(required)</span></span>
            <select class="bd-input" name="giveTo" [attr.aria-invalid]="!!form.errors()['giveToUserId']" [(ngModel)]="giveTo">
              <option value="">Choose</option>
              @for (t of others(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }
              <option value="nobody">Nobody, for now</option>
            </select>
            @if (form.errors()['giveToUserId']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        } @else { <p>They take care of no customers and have no open tasks.</p> }
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--danger" [disabled]="form.busy()">Remove from the team</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class RemoveForm {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  protected readonly form = new FormState();
  readonly person = input.required<TeamPerson>();
  readonly removed = output<void>();
  readonly closed = output<void>();
  protected readonly giveTo = signal('');
  protected readonly others = computed(() => this.account.team().filter((t) => t.id !== this.person().id));
  /** "2 customers and 1 open task", or nothing at all. */
  protected readonly has = computed(() => {
    const { customers, openTasks } = this.person();
    return [customers ? count(customers, 'customer', 'customers') : '', openTasks ? count(openTasks, 'open task', 'open tasks') : ''].filter(Boolean).join(' and ');
  });

  protected async save(): Promise<void> {
    if (this.has() && !this.giveTo()) return this.form.refuse({ giveToUserId: 'Choose who gets them.' });
    const to = this.giveTo();
    if (await this.form.run(() => this.api.removeFromTeam(this.person().id, to && to !== 'nobody' ? to : null))) this.removed.emit();
  }
}

/** /team. What everybody is doing, for everybody. Below it, for managers only: inviting, roles and removing. */
@Component({
  selector: 'bd-team',
  imports: [Hint, Icon, InviteForm, LinkWindow, Menu, PageTitle, ProblemCard, RemoveForm, Skeletons, TeamWorkView],
  template: `
    <div class="bd-stack">
      <bd-title help="team">Team</bd-title>
      @if (work.data(); as w) {
        <bd-team-work [work]="w" />
        @if (w.people.length === 1) {
          <div class="alone"><p>You work here alone now. When somebody joins, you see here what each of you did and has to do, so nobody does the same work twice.</p>
            @if (canInvite()) { <button type="button" class="bd-btn bd-btn--main" (click)="inviting.set(true)"><bd-icon name="plus" /> Invite somebody</button> }</div>
        }
      } @else if (work.problem(); as problem) { <bd-problem [problem]="problem" (retry)="work.reload()" /> }
      @else { <bd-skeletons [count]="2" /> }

      @if (!account.isManager()) { <p class="bd-muted">Only a manager can invite people, remove them or change a role.</p> }
      @else if (page.problem(); as problem) { <bd-problem [problem]="problem" (retry)="page.reload()" /> }
      @else if (page.data(); as p) {
        @if (full()) { <p class="bd-muted">Your team is full: {{ p.maxPeople }} people, open invites included. To invite somebody, first cancel an invite or remove somebody.</p> }

        <section class="bd-card" aria-labelledby="t-people">
          <div class="top"><div class="bd-label"><h2 id="t-people">People and roles</h2><bd-hint about="role" /></div>
            @if (canInvite() && p.people.length > 1) { <button type="button" class="bd-btn bd-btn--main" (click)="inviting.set(true)"><bd-icon name="plus" /> Invite somebody</button> }</div>
          <ul class="bd-divided">
            @for (t of p.people; track t.id) {
              <li>
                <div class="person bd-break"><p><strong>{{ t.name }}</strong>@if (t.id === account.me()?.userId) {&ngsp;<span class="bd-muted">(you)</span> } <span class="bd-chip bd-chip--plain">{{ roles[t.role] }}</span></p>
                  @if (t.email) { <p class="bd-muted bd-small">{{ t.email }}</p> }
                  @if (t.resetLinkExpiresUtc; as until) { <p class="bd-small">A link for a new password is open until {{ day(until) }}.</p> }</div>
                @if (canChange(t)) {
                  <bd-menu [label]="'Change: ' + t.name" text="Change">
                    @if (t.role === 'Member') { <button type="button" class="bd-btn" (click)="setRole(t, 'Owner')">Make a manager</button> }
                    @else { <button type="button" class="bd-btn" (click)="setRole(t, 'Member')">Make a member</button> }
                    @if (t.role === 'Member') { <button type="button" class="bd-btn" (click)="forgot(t)">Link for a new password</button> }
                    @if (t.resetLinkExpiresUtc) { <button type="button" class="bd-btn" (click)="act(() => api.cancelResetLink(t.id), 'Link cancelled. It no longer works.')">Cancel that link</button> }
                    @if (t.id !== account.me()?.userId) { <button type="button" class="bd-btn" (click)="removing.set(t)">Remove from the team</button> }
                  </bd-menu>
                }
              </li>
            }
          </ul></section>

        @if (p.invites?.length) {
          <section class="bd-card" aria-labelledby="t-invites"><h2 id="t-invites">Open invites</h2>
            <ul class="bd-divided">
              @for (i of p.invites; track i.id) {
                <li>
                  <div class="person bd-break"><p><strong>{{ i.email }}</strong> <span class="bd-chip bd-chip--plain">{{ roles[i.role] }}</span></p>
                    <p class="bd-small" [class.bd-urgent]="i.isExpired">{{ i.isExpired ? 'The link is too old. Make a new one.' : 'The link works until ' + day(i.expiresUtc) + '.' }}@if (i.invitedBy) { <span class="bd-muted"> Invited by {{ i.invitedBy }}.</span> }</p></div>
                  <div class="bd-actions">
                    @if (!i.isExpired || !full()) { <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'New link: ' + i.email" (click)="renew(i)">New link</button> }
                    <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'Cancel invite: ' + i.email" (click)="cancel(i)">Cancel invite</button></div>
                </li>
              }
            </ul></section>
        }

        @if (p.left?.length) {
          <section class="bd-card" aria-labelledby="t-left"><h2 id="t-left">Removed</h2>
            <p class="bd-muted">They can't sign in. Their name stays on what they did.</p>
            <ul class="bd-divided">
              @for (t of p.left; track t.id) {
                <li><div class="person bd-break"><p><strong>{{ t.name }}</strong></p>@if (t.email) { <p class="bd-muted bd-small">{{ t.email }}</p> }</div>
                  @if (!full()) { <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'Bring back: ' + t.name" (click)="bringBack(t)">Bring back</button> }</li>
              }
            </ul></section>
        }
        @if (!demo.isOn) { <p class="bd-muted bd-small">Everybody must be able to reach the same server. If the app runs only on your own computer, it works for one person.</p> }
      } @else { <bd-skeletons [count]="3" /> }
    </div>
    @if (inviting()) { <bd-invite-form (made)="inviting.set(false); link.set($event)" (closed)="inviting.set(false)" /> }
    @if (link(); as made) { <bd-link-window [link]="made" (closed)="link.set(null)" /> }
    @if (removing(); as person) { <bd-remove-form [person]="person" (removed)="gone(person)" (closed)="removing.set(null)" /> }
  `,
  styles: `
    .alone { display: grid; gap: var(--space-3); justify-items: start; max-width: 560px; }
    .top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2); }
    section { display: grid; gap: var(--space-2); }
    ul { list-style: none; padding: 0; }
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2) var(--space-3); padding: var(--space-3) 0; }
    .person { flex: 1 1 220px; min-width: 0; }
    .bd-chip { margin-left: var(--space-1); }
  `,
})
export class TeamPage {
  protected readonly demo = inject(DemoService);
  protected readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);

  protected readonly roles = ROLE_LABELS;
  protected readonly work = live(() => 'team-work', () => this.api.teamWork());
  /** Invites and who left: for a manager. A member asks for nothing here. */
  protected readonly page = live(() => `team ${this.account.me()?.role}`, async () => (this.account.isManager() ? this.api.teamPage() : null));
  protected readonly inviting = signal(false);
  protected readonly link = signal<MadeLink | null>(null);
  protected readonly removing = signal<TeamPerson | null>(null);
  protected readonly busy = signal(false);
  protected readonly full = computed(() => {
    const p = this.page.data();
    return !!p && p.people.length + (p.invites ?? []).filter((i) => !i.isExpired).length >= p.maxPeople;
  });

  protected readonly canInvite = computed(() => this.account.isManager() && !!this.page.data() && !this.full());

  constructor() {
    // What teammates do shows up by itself.
    const look = setInterval(() => document.visibilityState === 'visible' && this.work.reload(), LOOK_AGAIN_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(look));
  }

  protected day = (instant: string): string => formatInstant(instant, this.account.timeZone(), this.account.today());

  /** The last manager stays one, and nobody removes themselves: then there is nothing to choose. */
  protected canChange = (t: TeamPerson): boolean =>
    this.account.isManager() && (t.id !== this.account.me()?.userId || this.page.data()!.people.filter((p) => p.role === 'Owner').length > 1);

  protected async setRole(t: TeamPerson, role: Role): Promise<void> {
    const me = t.id === this.account.me()?.userId;
    const sure = await this.confirm.ask(role === 'Owner'
      ? { title: `Make ${t.name} a manager?`, text: 'A manager can invite and remove people, change the settings, import lists, and delete companies, people and deals.', yes: 'Make a manager', danger: false }
      : { title: me ? 'Make yourself a member?' : `Make ${t.name} a member?`, text: me ? 'You can no longer change the settings or the team. Another manager can make you a manager again.' : 'They keep their work, but can no longer change the settings or the team.', yes: 'Make a member' });
    if (sure) await this.act(() => this.api.setRole(t.id, role), me ? 'You are a member now.' : `${t.name} is a ${ROLE_LABELS[role].toLowerCase()} now.`);
  }

  protected async forgot(t: TeamPerson): Promise<void> {
    await this.act(async () => {
      const { email, expiresUtc, token } = await this.api.resetLink(t.id);
      this.link.set({ kind: 'reset', email, expiresUtc, token });
    });
  }

  protected async renew(i: Invite): Promise<void> {
    await this.act(async () => {
      const { invite, token } = await this.api.renewInvite(i.id);
      this.link.set({ kind: 'invite', email: invite.email, expiresUtc: invite.expiresUtc, token });
    });
  }

  protected async cancel(i: Invite): Promise<void> {
    if (await this.confirm.ask({ title: 'Cancel this invite?', text: `The link for ${i.email} stops working.`, yes: 'Cancel invite', no: 'Keep it' })) {
      await this.act(() => this.api.cancelInvite(i.id), 'Invite cancelled.');
    }
  }

  protected async bringBack(t: TeamPerson): Promise<void> {
    if (await this.confirm.ask({ title: `Bring ${t.name} back?`, text: 'They can sign in again with their old password. They have to connect their mailbox again.', yes: 'Bring back', danger: false })) {
      await this.act(() => this.api.bringBack(t.id), `${t.name} is on the team again.`);
    }
  }

  protected gone(person: TeamPerson): void {
    this.removing.set(null);
    this.toasts.show(`${person.name} is no longer on the team.`);
    void this.account.lookAgain();
  }

  protected async act(action: () => Promise<unknown>, done = ''): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await action();
      if (done) this.toasts.show(done);
      await this.account.lookAgain(); // the names and filters everywhere else follow at once
    } catch (error) {
      this.toasts.failed(error);
      this.page.reload(); // what was shown was not true any more
    } finally {
      this.busy.set(false);
    }
  }
}
