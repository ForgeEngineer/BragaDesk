import { Component, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { formatInstant } from '../core/dates';
import { MailKind, MailQuestion, Reply, ReplyContact } from '../core/models';
import { toProblem } from '../core/problem';
import { ReplyService, newsText, whoWrote } from '../core/reply.service';
import { ToastService } from '../core/toast.service';
import { Skeletons } from './bits';
import { Modal } from './modal';

/** One message from the user's mailbox. Always shown as plain text: nothing in it is a link, and nothing is loaded. */
@Component({
  selector: 'bd-reply-panel',
  imports: [FormsModule, Modal, RouterLink, Skeletons],
  template: `
    @if (replies.opened()) {
      <bd-modal [heading]="heading()" help="message" (closed)="replies.close()">
        <div class="bd-stack">
          @if (reply(); as r) {
            @let a = r.about;
            <p class="bd-muted bd-small bd-break">{{ when() }}@if (r.fromAddress) { · {{ r.fromName ?? a.name }} ({{ r.fromAddress }}) }</p>

            @if (a.kind === kinds.Undelivered) {
              <p class="bd-break">@if (a.addressFails) { This address doesn't work, so your email to {{ name() }} came back. It doesn't count as contact. Correct the address, or reach them another way. }
                @else { Your email to {{ name() }} didn't arrive, but the address seems to be right: the mailbox may be full, or their server refused the message. It doesn't count as contact. }</p>
            } @else if (r.isErased) {
              <p>You deleted this message when you disconnected your mailbox. It may still be there.</p>
            } @else {
              @if (a.subject) { <h3 class="bd-break">{{ a.subject }}</h3> }
              <p class="text bd-break">{{ r.text || 'They wrote nothing above the older messages.' }}</p>
              @if (r.files.length) {
                <div class="note bd-small"><p><strong>{{ r.files.length === 1 ? 'Attached file' : 'Attached files' }}</strong></p>
                  <ul>@for (f of r.files; track $index) { <li class="bd-break">{{ f }}</li> }</ul><p>Open it in your mailbox.</p></div>
              }
              @if (r.isCut) { <p class="bd-small">This message is longer. Open it in your mailbox to read the rest.</p> }
              @if (r.earlierText; as older) {
                <button type="button" class="bd-btn bd-btn--quiet older" [attr.aria-expanded]="earlier()" (click)="earlier.set(!earlier())">{{ earlier() ? 'Hide earlier messages' : 'Show earlier messages' }}</button>
                @if (earlier()) { <p class="text quoted bd-small bd-break">{{ older }}</p> }
              }
            }

            @if (a.optedOut) {
              <section class="ask" aria-label="Do not contact"><p class="bd-break">They said no, so {{ a.companyName ?? a.name }} is marked Do not contact.</p>
                <div class="bd-actions"><button type="button" class="bd-btn" [disabled]="busy()" (click)="undo(r)">Undo</button></div></section>
            }
            @switch (a.question) {
              @case (questions.WhoIsIt) {
                <section class="ask" aria-labelledby="who-is-it"><h3 id="who-is-it">Who is this from?</h3><p class="bd-small">Several contacts have this address.</p>
                  <div class="bd-actions">@for (c of r.contacts; track $index) { <button type="button" class="bd-btn" [disabled]="busy()" (click)="isFrom(r, c)">{{ c.name }}</button> }</div></section>
              }
              @case (questions.AddPerson) {
                <section class="ask" aria-labelledby="add-person"><h3 id="add-person">Add this person?</h3><p class="bd-small bd-break">{{ r.fromAddress }} is not one of your contacts at {{ a.companyName }}.</p>
                  <label class="bd-field"><span>Name <span class="bd-req">(required)</span></span><input class="bd-input" name="newPerson" autocomplete="off" [(ngModel)]="personName" /></label>
                  <div class="bd-actions"><button type="button" class="bd-btn" [disabled]="busy() || !personName().trim()" (click)="add(r, personName().trim())">Add this person</button>
                    <button type="button" class="bd-btn bd-btn--quiet" [disabled]="busy()" (click)="add(r, null)">Not now</button></div></section>
              }
              @case (questions.StopWriting) {
                <section class="ask" aria-labelledby="stop-writing"><h3 id="stop-writing">Do they want you to stop writing?</h3><p class="bd-small">Nothing was changed. “Yes” marks {{ a.companyName ?? a.name }} as Do not contact.</p>
                  <div class="bd-actions"><button type="button" class="bd-btn" [disabled]="busy()" (click)="stop(r, true)">Yes, stop writing</button>
                    <button type="button" class="bd-btn" [disabled]="busy()" (click)="stop(r, false)">No, they don't</button></div></section>
              }
            }
          } @else if (!error()) { <bd-skeletons [count]="2" /> }

          @if (error(); as text) { <p class="bd-error" role="alert">{{ text }}</p> }
          @if (reply(); as r) {
            <div class="bd-dialog__foot bd-actions">
              @if (replies.waiting(); as more) { @if (more.length) { <button type="button" class="bd-btn" (click)="replies.openAll(more)">Next message ({{ more.length }} more)</button> } }
              @if (r.canReply) { <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" (click)="answer(r)">Reply</button> }
              @if (link(); as to) { <a class="bd-btn" [class.bd-btn--main]="r.about.addressFails" [routerLink]="to" (click)="replies.close()">{{ r.about.addressFails ? 'Fix the address' : 'Open ' + (r.about.companyName ?? r.about.name) }}</a> }
              @else if (!r.canReply) { <button type="button" class="bd-btn" (click)="replies.close()">Close this message</button> }
            </div>
          }
        </div>
      </bd-modal>
    }
  `,
  styles: `
    h3 { font-size: 16px; }
    .text { white-space: pre-wrap; }
    .quoted { padding-left: var(--space-3); border-left: 3px solid var(--field-border); color: var(--muted); }
    .older { justify-self: start; margin-left: calc(-1 * var(--space-3)); }
    .note, .ask { display: grid; gap: var(--space-2); padding: var(--space-3); border: 1px solid var(--field-border); border-radius: var(--radius-control); }
    .note ul { margin: 0; padding: 0; }
    .bd-actions .bd-btn { max-width: 100%; }
  `,
})
export class ReplyPanel {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly toasts = inject(ToastService);
  protected readonly replies = inject(ReplyService);
  protected readonly kinds = MailKind;
  protected readonly questions = MailQuestion;

  protected readonly reply = signal<Reply | null>(null);
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly earlier = signal(false);
  protected readonly personName = signal('');

  protected readonly name = computed(() => (this.reply() ? whoWrote(this.reply()!.about) : ''));
  protected readonly heading = computed(() => {
    const about = this.reply()?.about;
    return !about ? 'Message' : about.kind === MailKind.Undelivered ? 'Your email came back'
      : about.kind === MailKind.SentElsewhere ? 'You wrote from another program' : about.kind === MailKind.Automatic ? `Automatic reply from ${this.name()}` : `Message from ${this.name()}`;
  });
  protected readonly when = computed(() => formatInstant(this.reply()!.about.occurredUtc, this.account.timeZone(), this.account.today()));
  protected readonly link = computed(() => {
    const about = this.reply()?.about;
    return about?.addressFails && about.personId ? ['/people', about.personId] : about?.companyId ? ['/companies', about.companyId] : about?.personId ? ['/people', about.personId] : null;
  });

  constructor() {
    effect(() => {
      const id = this.replies.opened();
      untracked(() => {
        this.reply.set(null);
        this.error.set('');
        this.earlier.set(false);
        if (id) void this.change(() => this.api.seeReply(id), id);
      });
    });
  }

  protected isFrom = (r: Reply, c: ReplyContact) => this.change(() => this.api.setReplyContact(r.about.id, { companyId: c.companyId, personId: c.personId }), r.about.id);
  protected stop = (r: Reply, stop: boolean) => this.change(() => this.api.answerStopWriting(r.about.id, stop), r.about.id);
  protected undo = (r: Reply) => this.change(() => this.api.undoReplyOptOut(r.about.id), r.about.id);

  protected async add(r: Reply, name: string | null): Promise<void> {
    if ((await this.change(() => this.api.addReplyPerson(r.about.id, name), r.about.id)) && name) this.toasts.show(`${name} is added.`);
  }

  protected async answer(r: Reply): Promise<void> {
    this.busy.set(true);
    await this.replies.answer(r);
    this.busy.set(false);
  }

  private async change(action: () => Promise<Reply>, id: string): Promise<boolean> {
    if (this.busy() && this.reply()) return false;
    this.busy.set(true);
    this.error.set('');
    try {
      const after = await action();
      if (this.replies.opened() !== id) return false;
      this.reply.set(after);
      this.personName.set(after.fromName ?? '');
      return true;
    } catch (error) {
      const problem = toProblem(error);
      if (this.replies.opened() === id) this.error.set(Object.values(problem.fields)[0] ?? problem.message);
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}

/** What came in and was not opened yet, on top of the Activity page. */
@Component({
  selector: 'bd-reply-news',
  template: `
    @if (replies.news(); as all) {
      @if (all.length) {
        <section class="bd-card" aria-labelledby="new-messages"><div class="bd-card__head"><h2 id="new-messages">New messages</h2></div>
          <ul class="bd-divided">
            @for (n of all; track n.id) {
              <li><div class="what"><p class="bd-break"><strong>{{ text(n) }}</strong></p>
                  @if (n.excerpt) { <p class="bd-small bd-break">{{ n.excerpt }}</p> }
                  @if (n.question) { <p class="bd-small bd-urgent">Needs your answer</p> }</div>
                <div class="bd-actions">
                  <button type="button" class="bd-btn" [attr.aria-label]="'Open: ' + text(n)" (click)="replies.open(n.id)">Open</button>
                  @if (n.optedOut) { <button type="button" class="bd-btn" [attr.aria-label]="'Undo: ' + text(n)" (click)="replies.undo(n.id)">Undo</button> }
                  @if (!n.question) { <button type="button" class="bd-btn bd-btn--quiet" [attr.aria-label]="'Got it: ' + text(n)" (click)="replies.seen(n.id)">Got it</button> }
                </div></li>
            }
          </ul>
          @if (replies.unseen() > all.length) { <p class="bd-muted bd-small">And {{ replies.unseen() - all.length }} more.</p> }
        </section>
      }
    }
  `,
  styles: `
    :host:not(:has(section)) { display: none; }
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2) var(--space-4); padding: var(--space-3) 0; }
    .what { flex: 1 1 260px; min-width: 0; }
  `,
})
export class ReplyNewsCard {
  protected readonly replies = inject(ReplyService);
  protected readonly text = newsText;
}
