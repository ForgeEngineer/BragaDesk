import { Component, ElementRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AccountService } from '../core/account.service';
import { AiService } from '../core/ai.service';
import { Api, Query, RecordKind } from '../core/api';
import { DemoService } from '../core/demo.service';
import { EmailService } from '../core/email.service';
import { MAILTO_MAX, mailtoLink, openLink } from '../core/links';
import { MessageService, MessageSubject } from '../core/message.service';
import { ActivityType, Channel, ComposeEmail, FilledMessage, MailboxState, MessageContext, MessageTemplate, Observation, Piece } from '../core/models';
import { toProblem } from '../core/problem';
import { ToastService } from '../core/toast.service';
import { Skeletons } from './bits';
import { AiOff } from './ai-off';
import { Hint } from './help';
import { Modal } from './modal';
import { StarterTemplates } from './templates';

/**
 * "Write message": a template filled in, to change and send. With a mailbox connected, "Send" sends the email from here.
 * Without one it opens in the user's own mail app, and a LinkedIn message is always copied; then "What happened?" opens,
 * filled in. However it leaves, the server checks it first and gives the exact text.
 */
@Component({
  selector: 'bd-message-panel',
  imports: [AiOff, FormsModule, Hint, Modal, Skeletons, StarterTemplates],
  template: `
    @if (messages.subject(); as subject) {
      <bd-modal #window heading="Write message" help="write-message" [asks]="!sending()" (closed)="messages.close()">
        <div class="bd-stack">
          @if (!compose()) { <p class="bd-muted bd-break">To {{ subject.name }}</p> }
          @if (templates(); as all) {
            @if (all.length) {
              <div class="bd-form-grid">
                <label class="bd-field"><span>Template</span>
                  <select class="bd-input" name="template" [(ngModel)]="templateId">
                    <option value="">Choose one</option>
                    @if (emails().length) { <optgroup label="Email">@for (t of emails(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }</optgroup> }
                    @if (linkedIns().length && !answersId()) { <optgroup label="LinkedIn">@for (t of linkedIns(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }</optgroup> }
                  </select></label>
                @if (subject.people.length && !answersId()) {
                  <label class="bd-field"><span>Who</span>
                    <select class="bd-input" name="who" [(ngModel)]="personId">
                      <option value="">Nobody in particular</option>
                      @for (p of subject.people; track p.id) { <option [value]="p.id">{{ p.name }}</option> }
                    </select></label>
                }
              </div>
            } @else if (!answersId()) { <bd-starter-templates (added)="loadTemplates()" /> }
          } @else if (!error()) { <bd-skeletons [count]="1" /> }

          @if (filled()) {
            @if (asWritten()) { <p class="bd-muted bd-small">This template is used exactly as written. You can still change this message by hand.</p> }
            @else if (templateId()) { <div class="draft">
              @if (ai.offBecause(); as why) { <bd-ai-off [why]="why" /> }
              @else {
                @if (demo.isOn) { <p class="bd-muted bd-small">Demo: the draft is a prepared example. In the real app the AI writes it for this customer.</p> }
                @else {
                <label class="bd-field"><span>Anything to mention? <span class="bd-req">(optional)</span></span>
                  <input class="bd-input" name="instruction" autocomplete="off" placeholder="We met at the chamber lunch" [attr.maxlength]="maxInstruction()" [(ngModel)]="instruction" /></label>
                }
                <div class="bd-actions">
                  <button type="button" class="bd-btn" [disabled]="drafting()" (click)="draft(subject)">{{ drafting() ? 'Writing…' : 'Draft with AI' }}</button>
                  @if (before()) { <button type="button" class="bd-btn bd-btn--quiet" (click)="undo()">Undo the draft</button> }
                </div>
                @if (ai.warning(); as text) { <p class="bd-muted bd-small">{{ text }}</p> }
              }
              <p class="bd-small" role="status">{{ draftNote() }}</p>
            </div> }
            @if (needsObservation()) {
              <div class="bd-field"><span class="bd-label"><label for="noticed">What did you notice about this {{ context()?.personId ? 'person' : 'company' }}? <span class="bd-req">(required)</span></label><bd-hint about="noticed" /></span>
                <textarea class="bd-input" id="noticed" data-kept name="observation" rows="3" aria-describedby="observation-help" [attr.maxlength]="context()?.observation?.maxLength ?? null" [(ngModel)]="observation" (change)="saveObservation()"></textarea>
                <span class="bd-muted bd-small" id="observation-help">One or two sentences. They go where the message says {{ token }}, and are kept for next time.</span></div>
            }
            @if (saved(); as o) {
              @if (o.usedNote) { <p class="note bd-small bd-break" role="status">{{ o.usedNote }} Write something new, or you will be asked before it goes out again.</p> }
              @if (o.isOld || renewed()) {
                <div class="note"><p class="bd-small">{{ o.oldNote ?? 'It has today’s date now.' }}</p>
                  <label class="bd-check"><input type="checkbox" name="stillTrue" [checked]="renewed()" [disabled]="renewed()" (change)="stillTrue()" /> Still true</label></div>
              }
            }
            @if (isEmail()) {
              <label class="bd-field"><span>Subject</span><input class="bd-input" name="subject" [(ngModel)]="subjectLine" /></label>
            }
            <label class="bd-field"><span>Message</span>
              <textarea class="bd-input text" [class.short]="isEmail()" name="body" rows="9" [(ngModel)]="body" [attr.aria-describedby]="isEmail() ? null : 'message-length'"></textarea></label>
            @if (isEmail()) {
              @if (context()?.footer && !context()?.footerRequired) {
                <label class="bd-check"><input type="checkbox" name="includeFooter" [(ngModel)]="includeFooter" /> Add my address and the opt-out sentence</label>
              }
              @if (footer(); as text) {
                <section class="preview" aria-labelledby="footer-title"><div class="bd-with-hint"><h3 id="footer-title">The app adds this under your message</h3><bd-hint about="footer" /></div><p class="bd-break footer">{{ text }}</p></section>
              }
            }
            @if (compose(); as c) {
              <section class="preview" aria-labelledby="preview-title">
                <h3 id="preview-title">What will be sent</h3>
                <dl class="bd-small">
                  <dt>From</dt><dd class="bd-break">{{ c.fromName }} ({{ c.fromAddress }})</dd>
                  <dt>To</dt><dd class="bd-break">@if (c.to) { {{ c.toName }} ({{ c.to }}) } @else { No email address }</dd>
                  <dt>Subject</dt><dd class="bd-break">{{ title() || 'No subject yet' }}</dd>
                </dl>
                <p class="bd-break whole">{{ sentText() }}</p>
              </section>
              <div class="follow">
                <label class="bd-check"><input type="checkbox" name="followUp" [(ngModel)]="followUp" /> Remind me to follow up</label>
                @if (followUp()) {
                  <label class="bd-field"><span>Remind me on</span><input class="bd-input" type="date" name="followUpOn" [min]="account.today()" [(ngModel)]="followUpOn" /></label>
                }
              </div>
            } @else if (isEmail()) {
              @if (emailNote(); as text) { <p class="bd-small" role="status">{{ text }} <a class="inline" href="/settings" (click)="leave($event, window, '/settings')">Open Settings</a></p> }
              @if (tooLong()) { <p class="bd-small" role="status">This is too long to hand over to your mail app. It will be copied instead: paste it into the email that opens.</p> }
              @if (!contact()?.email) { <p class="bd-small">There is no email address here, so the email opens without one.</p> }
            } @else {
              <p class="bd-muted bd-small" id="message-length">{{ written().length.toLocaleString('en-US') }} {{ written().length === 1 ? 'character' : 'characters' }}</p>
              @if (!contact()?.linkedIn) { <p class="bd-small">There is no LinkedIn profile here, so the message is only copied.</p> }
            }
          }

          @if (error() && (barred() || !filled())) { <p class="bd-error" role="alert">{{ error() }}</p> }
          @if (!barred() && filled()) {
            <div class="bd-dialog__foot">
              @if (error(); as text) { <p class="bd-error problem" role="alert">{{ text }}</p> }
              @if (missing().length) {
                <div class="warn bd-small" id="missing" role="status"><p>Before this can go out, it needs:</p>
                  <ul>@for (m of missing(); track m.piece) {
                    <li [class.ask]="!m.link && !m.field">@if (m.link; as link) { <a [href]="link" (click)="leave($event, window, link, m.field)">{{ m.label }}</a> }
                      @else if (m.field) { <button type="button" class="link" (click)="go(m.field)">{{ m.label }}</button> }
                      @else { {{ m.label }}: ask a manager to write it in Settings }</li>
                  }</ul></div>
              }
              @if (compose(); as c) {
                @if (demo.isOn) { <p class="bd-small"><strong>Demo: nothing is really sent.</strong> The message is only saved here.</p> }
                <p class="bd-muted bd-small count" id="send-note">{{ c.sentToday }} of {{ c.dailyLimit }} sent today.@if (blocked(); as why) { <strong class="why">{{ why }}</strong> }</p>
                <div class="buttons">
                  <button type="button" class="bd-btn bd-btn--main" [attr.aria-describedby]="missing().length ? 'missing send-note' : 'send-note'" [disabled]="sending() || !ready()" (click)="sendNow(subject, c)">{{ sending() ? 'Sending…' : 'Send' }}</button>
                  @if (!demo.isOn) { <button type="button" class="bd-btn" [disabled]="sending() || !ready(true)" (click)="hand(subject)">Open in my email app</button> }
                </div>
              } @else if (!isEmail() || !demo.isOn) {
                <button type="button" class="bd-btn bd-btn--main bd-btn--block" [attr.aria-describedby]="missing().length ? 'missing' : null" [disabled]="sending() || !ready(true)" (click)="hand(subject)">{{
                  isEmail() ? 'Open in my email app' : contact()?.linkedIn ? 'Copy and open LinkedIn' : 'Copy the message' }}</button>
              }
            </div>
          }
        </div>
      </bd-modal>
    }
  `,
  styles: `
    .text { min-height: 200px; }
    .short { height: 150px; min-height: 100px; } /* all of it is shown below, as it will be sent */
    .problem { margin-bottom: var(--space-2); }
    .footer { white-space: pre-wrap; }
    .preview { display: grid; gap: var(--space-2); padding: var(--space-3); border: 1px solid var(--field-border); border-radius: var(--radius-control); }
    .preview h3 { font-size: 15px; }
    dl { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: 2px var(--space-3); margin: 0; }
    dt { color: var(--muted); } dd { margin: 0; }
    .whole { padding-top: var(--space-2); border-top: 1px solid var(--border); white-space: pre-wrap; }
    .follow { display: flex; flex-wrap: wrap; align-items: end; gap: var(--space-2) var(--space-4); }
    .buttons { display: flex; flex-wrap: wrap; gap: var(--space-2); }
    .buttons > * { flex: 1 1 180px; }
    .count { margin-bottom: var(--space-2); }
    @media (max-height: 640px) { .warn { max-height: 116px; overflow: auto; } }
    .why { display: block; color: var(--text); }
    .inline { display: inline-block; padding: 12px 0; margin: -12px 0; font-weight: 600; }
    .draft { display: grid; gap: var(--space-2); padding: var(--space-3); border: 1px solid var(--border); border-radius: var(--radius-control); }
    .draft p:empty { display: none; }
    .note { padding: var(--space-2) var(--space-3); border: 1px solid var(--field-border); border-radius: var(--radius-control); }
    .warn { margin-bottom: var(--space-2); padding: var(--space-3); border: 1px solid var(--urgent); border-radius: var(--radius-control); }
    .warn ul { display: flex; flex-wrap: wrap; gap: 0 var(--space-4); margin: 0; padding: 0; list-style: none; }
    .warn .ask { flex: 1 0 100%; padding: var(--space-1) 0; }
    .warn a, .link { display: inline-flex; align-items: center; min-height: var(--tap); padding: 0; border: 0; background: none; color: var(--link, var(--accent)); font: inherit; font-weight: 600; text-decoration: underline; cursor: pointer; }
  `,
})
export class MessagePanel {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly emailing = inject(EmailService);
  private readonly toasts = inject(ToastService);
  private readonly router = inject(Router);
  protected readonly messages = inject(MessageService);

  protected readonly templates = signal<MessageTemplate[] | null>(null);
  protected readonly templateId = signal('');
  /** The message of theirs that this answers: same conversation, same person, and the footer is a choice. */
  protected readonly answersId = signal<string | undefined>(undefined);
  protected readonly personId = signal('');
  protected readonly filled = signal<FilledMessage | null>(null);
  protected readonly subjectLine = signal('');
  protected readonly body = signal('');
  protected readonly error = signal('');
  protected readonly ai = inject(AiService);
  protected readonly demo = inject(DemoService);
  protected readonly instruction = signal('');
  protected readonly observation = signal('');
  protected readonly drafting = signal(false);
  protected readonly draftNote = signal('');
  /** What the draft replaced. */
  protected readonly before = signal<{ subject: string; body: string } | null>(null);
  protected readonly token = OBSERVATION;
  protected readonly maxInstruction = computed(() => this.account.settings()?.limits.draftInstructionMaxLength ?? null);
  /** The footer, the observation and what is empty. Without it nothing can leave. */
  protected readonly context = signal<MessageContext | null>(null);
  /** "Still true" was ticked while this was open. */
  protected readonly renewed = signal(false);
  protected readonly asWritten = computed(() => !!this.templates()?.find((t) => t.id === this.templateId())?.useAsWritten);
  /** Only the user writes it: neither the template nor the AI fills it in. */
  protected readonly needsObservation = computed(() => `${this.subjectLine()} ${this.body()}`.includes(OBSERVATION));
  private readonly withObservation = (text: string): string => text.replaceAll(OBSERVATION, () => oneLine(this.observation()) || OBSERVATION);
  protected readonly title = computed(() => this.withObservation(this.subjectLine()).replace(/\s+/g, ' ').trim());
  protected readonly written = computed(() => this.withObservation(this.body()).trim());
  /** The saved observation, while this message says it. A changed one is new: nothing to tell about it. */
  protected readonly saved = computed<Observation | null>(() => {
    const o = this.context()?.observation;
    return o?.text && `${this.title()} ${this.written()}`.includes(o.text) ? o : null;
  });
  private run = 0;
  private contextRun = 0;
  private composeRun = 0;

  protected readonly emails = computed(() => (this.templates() ?? []).filter((t) => t.channel === Channel.Email));
  protected readonly linkedIns = computed(() => (this.templates() ?? []).filter((t) => t.channel === Channel.LinkedIn));
  protected readonly isEmail = computed(() => this.filled()?.channel === Channel.Email);
  protected readonly contact = computed(() => this.messages.subject()?.contact(this.personId()) ?? null);

  /** With a mailbox connected: who it is from and to, and what is added. Null: the email opens in the user's mail app. */
  protected readonly compose = signal<ComposeEmail | null>(null);
  /** They were marked Do not contact while this was open: there is no way to write to them from here. */
  protected readonly barred = signal(false);
  protected readonly includeFooter = signal(false);
  protected readonly followUp = signal(true);
  protected readonly followUpOn = signal('');
  protected readonly sending = signal(false);
  /** Stays the same until the outcome is known: the server never sends the same key twice. */
  private key = crypto.randomUUID() as string;
  protected readonly emailNote = computed(() => {
    const box = this.emailing.mailbox();
    return box?.state === MailboxState.PasswordNeeded ? box.message : '';
  });

  /** Why Send can't be pressed yet. The server checks all of this again. */
  protected readonly blocked = computed(() => {
    const c = this.compose();
    if (!c) return '';
    const left = `${this.title()} ${this.written()}`.match(/\{[^{}]*\}/)?.[0];
    return c.problem ? c.problem
      : this.missing().length ? ''
      : this.saved()?.isOld ? 'Tick “Still true”, or write something new.'
      : left ? `Replace ${left} with what it stands for.`
      : !this.title() ? 'Write a subject.'
      : !this.written() ? 'Write the message first.'
      : '';
  });

  /** Everything the message asks for that is empty, each with where to fill it in. The server checks the same. */
  protected readonly missing = computed<Missing[]>(() => {
    const [c, subject] = [this.context(), this.messages.subject()];
    if (!c || !subject || !this.filled()) return [];
    const text = `${this.title()} ${this.written()}`;
    const place = (field: string): Pick<Missing, 'link' | 'field'> => ({ link: '/settings', field });
    /** What a member can't fill in has no link to a field that is closed to them. */
    const business = (field: string): Pick<Missing, 'link' | 'field'> => (this.account.isManager() ? place(field) : {});
    const about = subject.companyId ? `/companies/${subject.companyId}` : `/people/${subject.personId}`;
    const all: (Missing & { missing: boolean })[] = [
      { piece: Piece.Observation, label: 'What you noticed', field: 'observation', missing: text.includes(OBSERVATION) },
      { piece: Piece.WhatWeDo, label: 'What we do', ...business('whatWeDo'), missing: text.includes('{WhatWeDo}') },
      { piece: Piece.MyName, label: 'Your name', ...place('name'), missing: text.includes('{MyName}') },
      { piece: Piece.MyBusiness, label: 'Your business name', ...business('accountName'), missing: text.includes('{MyBusiness}') },
      { piece: Piece.Company, label: 'A company', link: about, missing: text.includes('{Company}') },
      { piece: Piece.FirstName, label: 'A first name', ...(subject.people.length ? { field: 'who' } : { link: about }), missing: text.includes('{FirstName}') },
      { piece: Piece.PostalAddress, label: 'Your postal address', ...business('postalAddress'), missing: this.isEmail() },
    ];
    return all.filter((m) => m.missing && (m.piece === Piece.Observation || c.empty.includes(m.piece)));
  });
  /** `byHand`: for the ways that don't need the mailbox. */
  protected ready = (byHand = false): boolean =>
    !!this.context() && !this.missing().length && !this.saved()?.isOld && (byHand ? !!this.written() : !this.blocked());

  /** Exactly what the app adds under an email, whatever was changed above it; once they have replied it is a choice. */
  protected readonly footer = computed(() => {
    const c = this.context();
    return this.isEmail() && c && (c.footerRequired || this.includeFooter()) ? (c.footer ?? '') : '';
  });
  private readonly text = computed(() => [this.written(), this.footer()].filter(Boolean).join('\n\n'));
  protected readonly sentText = this.text;
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly mailto = (title: string, text: string): string => mailtoLink(this.contact()?.email?.value ?? null, title, text);
  protected readonly tooLong = computed(() => this.isEmail() && this.mailto(this.title(), this.text()).length > MAILTO_MAX);

  constructor() {
    effect(() => {
      const subject = this.messages.subject();
      if (subject) untracked(() => this.reset(subject));
    });
    effect(() => {
      const [template, person, subject] = [this.templateId(), this.personId(), this.messages.subject()];
      untracked(() => void this.fill(subject, template, person));
    });
    effect(() => {
      const [subject, person] = [this.messages.subject(), this.personId()];
      untracked(() => void this.loadContext(subject, person));
    });
    effect(() => {
      const [subject, person, wanted] = [this.messages.subject(), this.personId(), this.isEmail() && this.emailing.connected()];
      untracked(() => void this.loadCompose(wanted ? subject : null, person));
    });
  }

  private async loadContext(subject: MessageSubject | null, personId: string): Promise<void> {
    const mine = ++this.contextRun;
    if (!subject) return this.context.set(null);
    try {
      const context = await this.api.messageContext(this.about(subject, personId));
      if (mine !== this.contextRun) return;
      const before = this.context()?.observation.text ?? '';
      this.barred.set(false);
      this.context.set(context);
      // What the user is writing stays; otherwise the box starts with what is saved.
      const saved = context.observation.text ?? '';
      if (!this.observation().trim() || oneLine(this.observation()) === before) this.observation.set(saved);
      // An unsent message comes back as text: its observation goes back into the box, where it can be changed.
      if (saved && this.messages.unsent()) {
        this.subjectLine.update((t) => t.replaceAll(saved, () => OBSERVATION));
        this.body.update((t) => t.replaceAll(saved, () => OBSERVATION));
      }
    } catch (error) {
      if (mine !== this.contextRun) return;
      const problem = toProblem(error);
      this.context.set(null);
      this.barred.set(problem.code === 'do_not_contact');
      this.error.set(problem.message);
    }
  }

  /** What is in the box becomes the company's observation, new and unused. False: it could not be saved. */
  protected async saveObservation(): Promise<boolean> {
    const [c, text, subject] = [this.context(), oneLine(this.observation()), this.messages.subject()];
    if (!c || !this.needsObservation() || !text || text === c.observation.text) return true;
    return this.changeObservation(c, subject, () => this.api.writeObservation(...observedBy(c), text));
  }

  protected async stillTrue(): Promise<void> {
    const [c, subject] = [this.context(), this.messages.subject()];
    if (c && (await this.changeObservation(c, subject, () => this.api.observationStillTrue(...observedBy(c))))) this.renewed.set(true);
  }

  private async changeObservation(c: MessageContext, subject: MessageSubject | null, change: () => Promise<Observation>): Promise<boolean> {
    this.error.set('');
    try {
      const observation = await change();
      this.renewed.set(false);
      // Somebody else may have been chosen in the meantime.
      if (this.messages.subject() === subject) this.context.update((now) => (now && now.companyId === c.companyId && now.personId === c.personId ? { ...now, observation } : now));
      return true;
    } catch (error) {
      const problem = toProblem(error);
      this.error.set(Object.values(problem.fields)[0] ?? problem.message);
      return false;
    }
  }

  /** To a field of this panel that is still empty. */
  protected go(field: string): void {
    this.host.nativeElement.querySelector<HTMLElement>(`[name="${field}"]`)?.focus();
  }

  /** To where something is missing. Asks first, like every other way out of this window. */
  protected async leave(event: Event, window: Modal, link: string, field?: string): Promise<void> {
    event.preventDefault();
    if (await window.askToClose()) await this.router.navigate([link], { fragment: field });
  }

  private async loadCompose(subject: MessageSubject | null, personId: string): Promise<void> {
    const mine = ++this.composeRun;
    if (!subject) return this.compose.set(null);
    try {
      const compose = await this.api.composeEmail(this.about(subject, personId));
      if (mine === this.composeRun) this.compose.set(compose);
    } catch (error) {
      if (mine !== this.composeRun) return;
      const problem = toProblem(error);
      this.compose.set(null);
      this.barred.set(problem.code === 'do_not_contact');
      this.error.set(problem.message);
      void this.emailing.load();
    }
  }

  protected async sendNow(subject: MessageSubject, c: ComposeEmail): Promise<void> {
    if (this.sending() || !c.to) return;
    this.sending.set(true);
    this.error.set('');
    try {
      if (!(await this.saveObservation())) return;
      const [title, body, personId, answersId] = [this.title(), this.written(), this.personId(), this.answersId()];
      const outcome = await this.emailing.send({
        key: this.key, ...this.about(subject, this.personId()), to: c.to, subject: title, body,
        includeFooter: this.includeFooter(), seenFooter: this.footer(), followUp: this.followUp(), ...(this.followUpOn() ? { followUpOn: this.followUpOn() } : {}),
      }, subject.seenContact);
      if (outcome.done || outcome.again) this.key = crypto.randomUUID();
      if (outcome.done) {
        if (this.messages.subject() === subject) this.messages.close();
      } else if (!this.messages.subject()) {
        this.messages.reopen(subject, personId, { subject: title, body, problem: outcome.message, answersId });
      } else {
        this.error.set(outcome.message);
        await Promise.all([this.loadCompose(this.messages.subject(), this.personId()), this.loadContext(this.messages.subject(), this.personId())]);
      }
    } finally {
      this.sending.set(false);
    }
  }

  private about = (subject: MessageSubject, personId: string) => ({ ...whoOf(subject, personId), ...(this.answersId() ? { answersId: this.answersId()! } : {}) });

  private reset(subject: MessageSubject): void {
    this.key = this.messages.unsent()?.key ?? crypto.randomUUID();
    this.compose.set(null);
    this.context.set(null);
    this.renewed.set(false);
    this.includeFooter.set(false);
    this.followUp.set(true);
    this.followUpOn.set(this.account.followUpOn());
    this.templateId.set('');
    this.instruction.set('');
    this.observation.set('');
    this.personId.set(subject.personId);
    const unsent = this.messages.unsent();
    this.answersId.set(unsent?.answersId);
    this.error.set(unsent?.problem ?? '');
    if (unsent) {
      // No template: the text is the one that was not sent.
      this.subjectLine.set(unsent.subject);
      this.body.set(unsent.body);
      this.filled.set({ channel: Channel.Email, subject: unsent.subject, body: unsent.body });
    }
    void this.loadTemplates();
  }

  protected async loadTemplates(): Promise<void> {
    this.templates.set(null);
    try {
      this.templates.set((await this.api.templates()).items);
    } catch (error) {
      this.error.set(toProblem(error).message);
    }
  }

  private async fill(subject: MessageSubject | null, templateId: string, personId: string): Promise<void> {
    const mine = ++this.run;
    this.drafting.set(false);
    this.before.set(null);
    this.draftNote.set('');
    if (!subject || !templateId) {
      if (!subject || !this.messages.unsent()) this.filled.set(null);
      return;
    }
    this.messages.unsent.set(null); // another text was chosen
    const who: Query = whoOf(subject, personId);
    this.error.set('');
    try {
      const message = await this.api.fillTemplate(templateId, who);
      if (mine !== this.run) return;
      if (!this.answersId()) this.subjectLine.set(message.subject ?? ''); // an answer keeps the subject of the conversation
      this.body.set(message.body);
      this.filled.set(message);
    } catch (error) {
      if (mine !== this.run) return;
      this.filled.set(null);
      this.error.set(toProblem(error).message);
    }
  }

  /** Replaces the text, which stays editable; "Undo the draft" brings the old one back. */
  protected async draft(subject: MessageSubject): Promise<void> {
    if (this.drafting()) return;
    const mine = ++this.run;
    this.drafting.set(true);
    this.error.set('');
    this.draftNote.set('');
    try {
      const { message, isDraft } = await this.api.draftMessage(this.templateId(), { ...whoOf(subject, this.personId()), instruction: this.instruction().trim() });
      if (mine !== this.run) return;
      this.before.set({ subject: this.subjectLine(), body: this.body() });
      if (!this.answersId()) this.subjectLine.set(message.subject ?? '');
      this.body.set(message.body);
      this.filled.set(message);
      this.draftNote.set(isDraft ? this.demo.isOn ? 'Here is a prepared example. Change what you like.' : 'Here is a draft. Read it and change what you like.' : "The AI's draft didn't pass our checks, so this is the plain template.");
    } catch (error) {
      if (mine === this.run) this.error.set(`${toProblem(error).message} Your message is as it was.`);
    } finally {
      if (mine === this.run) this.drafting.set(false);
      void this.ai.load();
    }
  }

  protected undo(): void {
    const { subject, body } = this.before()!;
    this.subjectLine.set(subject);
    this.body.set(body);
    this.before.set(null);
    this.draftNote.set('');
  }

  /**
   * Copies it, or opens it in the user's own mail app, once the server has checked it: the text is the server's. Text to copy
   * is copied before the mail app or the profile opens: once this page is no longer in front, the browser refuses to copy. If
   * it fails, nothing opens and nothing is lost.
   */
  protected async hand(subject: MessageSubject): Promise<void> {
    if (this.sending()) return;
    this.sending.set(true);
    this.error.set('');
    try {
      if (!(await this.saveObservation())) return;
      const [email, personId, contact] = [this.isEmail(), this.personId(), this.contact()];
      const checked = await this.emailing.check({
        ...this.about(subject, personId), channel: email ? Channel.Email : Channel.LinkedIn, subject: email ? this.title() : null, body: this.written(),
        includeFooter: this.includeFooter(), seenFooter: this.footer(),
      }, subject.seenContact);
      if (this.messages.subject() !== subject) return; // closed in the meantime
      if ('message' in checked) {
        this.error.set(checked.message);
        await this.loadContext(subject, personId);
        return;
      }

      const title = checked.subject ?? '';
      const link = email ? this.mailto(title, checked.text) : (contact?.linkedIn?.href ?? '');
      const tooLong = email && link.length > MAILTO_MAX;
      if (!email || tooLong) {
        try {
          await navigator.clipboard.writeText(checked.text);
        } catch {
          return this.error.set("The message couldn't be copied. Select the text and copy it yourself.");
        }
        this.toasts.show(email ? 'The text was too long for your mail app, so it is copied. Paste it into the email.' : 'Message copied. Paste it on LinkedIn.');
      }
      if (link) openLink(tooLong ? this.mailto(title.slice(0, 200), '') : link, email);

      const used = this.saved()?.text ?? undefined;
      this.messages.close();
      if (email) subject.log(ActivityType.Email, personId, title ? `Sent an email: ${title}` : 'Sent an email', used);
      else subject.log(ActivityType.LinkedIn, personId, 'Sent a LinkedIn message', used);
    } finally {
      this.sending.set(false);
    }
  }
}

/** Something the message needs, and where to fill it in: a page (and its field), or a field of this panel. */
interface Missing {
  piece: number;
  label: string;
  link?: string;
  field?: string;
}

const OBSERVATION = '{Observation}';

const whoOf = (subject: MessageSubject, personId: string): { companyId?: string; personId?: string } => ({
  ...(subject.companyId ? { companyId: subject.companyId } : {}),
  ...(personId ? { personId } : {}),
});

/** As the server keeps it: one line. */
const oneLine = (text: string): string => text.trim().replace(/\s+/g, ' ');

const observedBy = (c: MessageContext): [RecordKind, string] => (c.companyId ? ['companies', c.companyId] : ['people', c.personId!]);


