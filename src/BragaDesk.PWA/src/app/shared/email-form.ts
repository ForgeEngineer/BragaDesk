import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { DemoService } from '../core/demo.service';
import { EmailService } from '../core/email.service';
import { FormState } from '../core/form-state';
import { EmailStatus, Mailbox, MailboxCheck, MailboxCheckPart, MailboxState } from '../core/models';
import { formatInstant } from '../core/dates';
import { ReplyService } from '../core/reply.service';
import { ToastService } from '../core/toast.service';
import { Skeletons } from './bits';
import { Hint } from './help';
import { Icon } from './icon';
import { PasswordField } from './password-field';

/** Settings → Email: the user's own mailbox. */
@Component({
  selector: 'bd-email-form',
  imports: [FormsModule, Hint, Icon, PasswordField, Skeletons],
  template: `
    @if (demo.isOn) {
      <p class="bd-break"><strong>Demo: email is only pretend.</strong> You can write a message and press Send. It is saved with the customer, as in the real app, but nothing leaves this demo.</p>
      <p>That is why no mailbox can be connected here. Never type the password of your email in a demo.</p>
      <p class="bd-muted bd-small">In the real app you connect your own mailbox here. Then you send from it, and the replies of your customers show up on Today.</p>
    }
    @else if (emails.mailbox(); as box) {
      <p class="bd-break" role="status">
        @if (box.state === states.Connected) { Connected as <strong>{{ box.settings!.emailAddress }}</strong>. {{ box.sentToday }} of {{ box.dailyLimit }} sent today. }
        @else if (box.message) { <strong>{{ box.message }}</strong> }
        @else { Not connected. Emails open in your own email app. Connect your mailbox to send them from here. }
      </p>
      @if (box.state === states.Connected) {
        <section class="replies" aria-labelledby="replies-title"><h3 id="replies-title">Replies</h3>
          @if (box.readsReplies) {
            <p class="bd-small">Your mailbox is checked every 5 minutes, while the app is running. It is only read: nothing in it is changed. Only messages from your contacts, and answers to your emails, are kept here.</p>
            <p role="status">{{ replies.checking() ? 'Checking…' : checked() }}</p>
            @if (box.checkProblem; as problem) { <p class="bd-error bd-break" role="alert">The last check didn't work. {{ problem }}</p> }
            <div class="bd-actions"><button type="button" class="bd-btn" [disabled]="replies.checking()" (click)="checkNow()">Check now</button></div>
            <label class="bd-check"><input type="checkbox" name="notify" [checked]="replies.notifies()" (change)="notify($event)" /> Show browser notifications when someone replies</label>
            @if (notifyNote(); as text) { <p class="bd-small" role="status">{{ text }}</p> }
          } @else { <p class="bd-small">To see replies here, fill in the incoming server below.</p> }
        </section>
      }
      @if (box.state !== states.NotSetUp) {
        <form class="bd-stack" (ngSubmit)="save()" novalidate>
          <div class="bd-form-grid">
            <label class="bd-field"><span>Your name, as people see it <span class="bd-req">(required)</span></span>
              <input class="bd-input" name="fromName" autocomplete="name" [attr.aria-invalid]="!!form.errors()['fromName']" [(ngModel)]="values.fromName" />
              @if (form.errors()['fromName']; as m) { <span class="bd-error">{{ m }}</span> }</label>
            <label class="bd-field"><span>Email address <span class="bd-req">(required)</span></span>
              <input class="bd-input" type="email" name="emailAddress" autocomplete="email" [attr.aria-invalid]="!!form.errors()['emailAddress']" [(ngModel)]="values.emailAddress" (change)="suggest(false)" />
              @if (form.errors()['emailAddress']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          </div>
          <div class="bd-stack bd-stack--tight">
            <button type="button" class="bd-btn suggest" [disabled]="form.busy()" (click)="suggest(true)">Suggest servers</button>
            <p class="bd-small note" role="status">{{ note() }}</p>
          </div>
          <div class="bd-form-grid">
            <label class="bd-field"><span>Username <span class="bd-req">(required)</span></span>
              <input class="bd-input" name="username" autocomplete="off" autocapitalize="none" spellcheck="false" [attr.aria-invalid]="!!form.errors()['username']" [(ngModel)]="values.username" />
              <span class="bd-muted bd-small">Usually your whole email address.</span>
              @if (form.errors()['username']; as m) { <span class="bd-error">{{ m }}</span> }</label>
            <bd-password label="Mailbox password" autocomplete="new-password" [required]="!saved()" [help]="saved() ? 'Saved. Leave it empty to keep it.' : 'Kept encrypted, and never shown again.'"
              [error]="form.errors()['password']" [(value)]="password" />
          </div>
          <fieldset>
            <legend>Sending (SMTP)</legend>
            <div class="bd-form-grid">
              <label class="bd-field"><span>Outgoing server <span class="bd-req">(required)</span></span>
                <input class="bd-input" name="smtpHost" autocomplete="off" autocapitalize="none" spellcheck="false" [attr.aria-invalid]="!!form.errors()['smtpHost']" [(ngModel)]="values.smtpHost" />
                @if (form.errors()['smtpHost']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              <label class="bd-field"><span>Outgoing port</span>
                <select class="bd-input" name="smtpPort" [attr.aria-invalid]="!!form.errors()['smtpPort']" [(ngModel)]="values.smtpPort">@for (p of ports(box.limits.smtpPorts, values.smtpPort); track p) { <option [ngValue]="p">{{ p }}</option> }</select>
                @if (form.errors()['smtpPort']; as m) { <span class="bd-error">{{ m }}</span> }</label>
            </div>
          </fieldset>
          <fieldset>
            <legend>Incoming mail (IMAP), optional</legend>
            <div class="bd-form-grid">
              <label class="bd-field"><span>Incoming server <span class="bd-req">(optional)</span></span>
                <input class="bd-input" name="imapHost" autocomplete="off" autocapitalize="none" spellcheck="false" [attr.aria-invalid]="!!form.errors()['imapHost']" [(ngModel)]="values.imapHost" />
                @if (form.errors()['imapHost']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              <label class="bd-field"><span>Incoming port</span>
                <select class="bd-input" name="imapPort" [attr.aria-invalid]="!!form.errors()['imapPort']" [(ngModel)]="values.imapPort">@for (p of ports(box.limits.imapPorts, values.imapPort); track p) { <option [ngValue]="p">{{ p }}</option> }</select>
                @if (form.errors()['imapPort']; as m) { <span class="bd-error">{{ m }}</span> }</label>
            </div>
            <div class="copy"><label class="bd-check"><input type="checkbox" name="saveCopy" [(ngModel)]="values.saveCopy" /> Put a copy in my Sent folder</label>
              <p class="bd-muted bd-small">Turn this off if every email shows up there twice: then your provider already does it.</p></div>
          </fieldset>
          <div class="bd-field limit"><span class="bd-label"><label for="daily-limit">Most emails in a day <span class="bd-req">(required)</span></label><bd-hint about="daily-limit" /></span>
            <input class="bd-input" id="daily-limit" type="number" step="1" name="dailyLimit" [min]="box.limits.dailyLimit.min" [max]="box.limits.dailyLimit.max" [attr.aria-invalid]="!!form.errors()['dailyLimit']" [(ngModel)]="values.dailyLimit" />
            <span class="bd-muted bd-small">From {{ box.limits.dailyLimit.min }} to {{ box.limits.dailyLimit.max }}. Test emails count too.</span>
            @if (form.errors()['dailyLimit']; as m) { <span class="bd-error">{{ m }}</span> }</div>

          @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
          <div role="status" class="result">
            @if (testing()) { <p>Checking your mailbox…</p> }
            @if (check(); as c) {
              <ul class="checks" aria-label="Result of the test">
                @for (part of [c.sending, c.incoming, c.sentFolder]; track part.name) {
                  <li><span class="mark" [class.good]="part.works" [class.bad]="part.works === false"><bd-icon [name]="part.works ? 'check' : part.works === false ? 'close' : 'info'" [size]="18" /></span>
                    <span class="bd-break"><strong>{{ part.name }}{{ word(part) }}:</strong> {{ part.message }}</span></li>
                }
              </ul>
            }
          </div>
          <div class="bd-actions">
            <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save and test</button>
            @if (box.state === states.Connected) {
              <button type="button" class="bd-btn" [disabled]="form.busy()" (click)="test()">Test connection</button>
              <button type="button" class="bd-btn" [disabled]="form.busy()" (click)="sendTest()">Send me a test email</button>
            }
            @if (saved()) { <button type="button" class="bd-btn bd-btn--quiet" [disabled]="form.busy()" (click)="disconnect()">Disconnect</button> }
          </div>
        </form>
      }
    } @else { <bd-skeletons [count]="2" /> }
  `,
  styles: `
    :host { display: grid; gap: var(--space-4); }
    fieldset { min-width: 0; margin: 0; padding: 0; border: 0; }
    legend { padding: 0; margin-bottom: var(--space-2); font-weight: 700; }
    .replies { display: grid; gap: var(--space-3); padding: var(--space-3) var(--space-4); border: 1px solid var(--field-border); border-radius: var(--radius-control); }
    .replies h3 { font-size: 16px; }
    .suggest { justify-self: start; }
    .note:empty, .result:empty { display: none; }
    .copy { margin-top: var(--space-3); }
    .limit { width: min(260px, 100%); }
    .checks { display: grid; gap: var(--space-2); margin: 0; padding: var(--space-3); list-style: none; border: 1px solid var(--border); border-radius: var(--radius-control); }
    .checks li { display: flex; gap: var(--space-2); }
    .mark { flex: none; padding-top: 2px; color: var(--muted); }
    .good { color: var(--accent); } .bad { color: var(--urgent); }
  `,
})
export class EmailForm {
  protected readonly demo = inject(DemoService);
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  protected readonly emails = inject(EmailService);
  protected readonly form = new FormState();
  protected readonly states = MailboxState;

  protected values = { fromName: '', emailAddress: '', username: '', smtpHost: '', smtpPort: 465, imapHost: '', imapPort: 993, saveCopy: true, dailyLimit: 20 };
  protected readonly password = signal('');
  protected readonly note = signal('');
  protected readonly testing = signal(false);
  protected readonly check = signal<MailboxCheck | null>(null);
  protected readonly saved = computed(() => {
    const state = this.emails.mailbox()?.state;
    return state === MailboxState.Connected || state === MailboxState.PasswordNeeded;
  });
  /** One key per test email: a double click sends one. */
  private testKey = crypto.randomUUID() as string;

  protected readonly replies = inject(ReplyService);
  private readonly result = signal('');
  protected readonly notifyNote = signal('');
  protected readonly checked = computed(() => {
    const at = this.emails.mailbox()?.lastCheckedUtc;
    const last = at ? `Last checked: ${formatInstant(at, this.account.timeZone(), this.account.today())}.` : 'Not checked yet.';
    return this.result() ? `${this.result()}. ${last}` : last;
  });

  protected async checkNow(): Promise<void> {
    this.result.set(await this.replies.checkNow());
  }

  protected async notify(event: Event): Promise<void> {
    const box = event.target as HTMLInputElement;
    this.notifyNote.set(await this.replies.setNotifies(box.checked));
    box.checked = this.replies.notifies();
  }

  constructor() {
    // Filled in once, together with the first time it shows: an answer that comes later would wipe out what is being typed.
    const filled = effect(() => {
      const box = this.emails.mailbox();
      if (!box) return;
      untracked(() => this.show(box));
      filled.destroy();
    });
    void this.emails.load();
  }

  private show(box: Mailbox): void {
    const s = box.settings;
    this.values = {
      fromName: s?.fromName ?? this.account.me()!.name,
      emailAddress: s?.emailAddress ?? '',
      username: s?.username ?? '',
      smtpHost: s?.smtpHost ?? '',
      smtpPort: s?.smtpPort ?? box.limits.smtpPorts[0],
      imapHost: s?.imapHost ?? '',
      imapPort: s?.imapPort ?? box.limits.imapPorts[0],
      saveCopy: s?.saveCopy ?? true,
      dailyLimit: box.dailyLimit,
    };
  }

  protected ports = (standard: number[], current: number): number[] => (standard.includes(current) ? standard : [...standard, current]);

  /** Not by color alone, and for those who can't see the mark. */
  protected word = (part: MailboxCheckPart): string => (part.works ? ' works' : part.works === false ? ' does not work' : '');

  /** By itself only while there is nothing typed that it would replace. */
  protected async suggest(asked: boolean): Promise<void> {
    if (!asked && (this.values.smtpHost || !this.values.emailAddress.includes('@'))) return;
    const found = await this.form.run(async () => {
      let servers;
      try {
        servers = await this.api.suggestServers(this.values.emailAddress.trim());
      } catch (error) {
        const fields = (error as { error?: { errors?: { email?: string[] } } }).error?.errors;
        if (!fields?.email) throw error;
        if (asked) this.form.refuse({ emailAddress: fields.email[0] });
        return;
      }
      const { note, ...values } = servers;
      this.values = { ...this.values, ...values, username: this.values.username || this.values.emailAddress.trim() };
      this.note.set(note ?? 'These are the usual servers for your address. You can change them.');
    });
    if (!found) this.note.set('');
  }

  protected async save(): Promise<void> {
    const v = this.values;
    const { min, max } = this.emails.mailbox()!.limits.dailyLimit;
    const errors: Record<string, string> = {};
    if (!v.fromName.trim()) errors['fromName'] = 'Write your name.';
    if (!v.emailAddress.trim()) errors['emailAddress'] = 'Write your email address.';
    if (!v.username.trim()) errors['username'] = 'Write the username.';
    if (!this.password() && !this.saved()) errors['password'] = 'Write the password.';
    if (!v.smtpHost.trim()) errors['smtpHost'] = 'Write the server, or press "Suggest servers".';
    if (!Number.isInteger(v.dailyLimit) || v.dailyLimit < min || v.dailyLimit > max) errors['dailyLimit'] = `Write a whole number from ${min} to ${max}.`;
    if (Object.keys(errors).length) return this.form.refuse(errors);
    this.check.set(null);
    const imapHost = v.imapHost.trim() || null;
    const saved = await this.form.run(async () =>
      this.emails.mailbox.set(await this.api.saveMailbox({ ...v, imapHost, imapPort: imapHost ? v.imapPort : null, password: this.password() || null })));
    if (!saved) return;
    this.password.set('');
    this.toasts.show('Email settings saved.');
    await this.test();
  }

  protected async test(): Promise<void> {
    this.check.set(null);
    this.testing.set(true);
    await this.form.run(async () => this.check.set(await this.api.testMailbox()));
    this.testing.set(false);
  }

  protected async sendTest(): Promise<void> {
    await this.form.run(async () => {
      const sent = await this.api.sendTestEmail(this.testKey);
      this.testKey = crypto.randomUUID();
      if (sent.status === EmailStatus.Sent) this.toasts.show(`Test email sent to ${sent.toAddress}. Look in your inbox.`);
      else if (sent.status === EmailStatus.Failed) this.form.error.set(`Not sent. ${sent.problem}`);
      else this.form.error.set("The connection was lost at the last moment, so we don't know if it was sent. Look in your inbox.");
    });
    await this.emails.load();
  }

  protected async disconnect(): Promise<void> {
    const sure = await this.confirm.ask({
      title: 'Disconnect your mailbox?', text: 'Your saved password is deleted. Replies are no longer read, and emails open in your own email app again.', yes: 'Disconnect',
    });
    if (!sure) return;
    const saved = this.emails.mailbox()?.savedMessages ?? 0;
    const erase = saved > 0 && (await this.confirm.ask({
      title: 'Delete the saved messages too?', yes: 'Delete them', no: 'Keep them',
      text: `${saved === 1 ? '1 message' : `${saved} messages`} from your mailbox ${saved === 1 ? 'is' : 'are'} saved here. Your timeline still shows that there was an email. Your mailbox itself is not changed.`,
    }));
    this.check.set(null);
    const gone = await this.form.run(async () => this.emails.mailbox.set(await this.api.disconnectMailbox(erase)));
    if (gone) this.toasts.show(erase ? 'Mailbox disconnected. The password and the saved messages are deleted.' : 'Mailbox disconnected. The password is deleted.');
  }
}
