import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { AccountService } from './account.service';
import { Api } from './api';
import { UNSENT_EMAIL } from './auth.service';
import { Browser } from './browser';
import { ConfirmService } from './confirm.service';
import { DemoService } from './demo.service';
import { ANYWAY } from './contact-guard.service';
import { MessageService, UnsentEmail } from './message.service';
import { EmailInput, EmailStatus, Mailbox, MailboxState, MessageAnswers, MessageCheckInput, SentEmail } from './models';
import { Problem, isUnreachable, toProblem } from './problem';
import { ToastService } from './toast.service';

/** What happened to one press on Send. `again`: nothing was sent, and the text is still there to change. */
export type SendOutcome = { done: true } | { done: false; message: string; again: boolean; changed?: boolean };

/** A message that leaves in another way: the complete text, or why it stays here. */
export type CheckOutcome = { subject: string | null; text: string } | { message: string };

const NOTHING_YET: MessageAnswers = { evenIfRecent: false, observationAgain: false, wordsAnyway: false };

const NO_ANSWER = "The answer never arrived, so we don't know yet if this was sent. Press Send again to find out: the same message never goes out twice.";
const POLL_MS = 1000;
const POLLS = 180;

const QUESTIONS: Record<string, { answer: keyof MessageAnswers; text: string; yes: string } | undefined> = {
  emailed_recently: { answer: 'evenIfRecent', text: 'Send anyway?', yes: 'Send anyway' },
  words_to_avoid: { answer: 'wordsAnyway', text: 'Send anyway?', yes: 'Send anyway' },
  observation_used: { answer: 'observationAgain', text: 'What you noticed is in this message too. Use it again?', yes: 'Use it again' },
};

/**
 * Sending from the user's own mailbox. Each message has a key: it stays the same until the outcome is known, so a double
 * click, a reload or a lost answer can never send it twice. The message being sent is kept in this tab until then.
 */
@Injectable({ providedIn: 'root' })
export class EmailService {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly browser = inject(Browser);
  private readonly confirm = inject(ConfirmService);
  private readonly messages = inject(MessageService);
  private readonly toasts = inject(ToastService);
  private readonly demo = inject(DemoService);

  readonly mailbox = signal<Mailbox | null>(null);
  readonly connected = computed(() => this.mailbox()?.state === MailboxState.Connected);
  /** Messages nobody knows the outcome of. The shell asks about them until they are settled. */
  readonly unknown = signal<SentEmail[]>([]);
  private started = '';

  constructor() {
    effect(() => {
      const user = this.account.me()?.userId;
      if (!user || user === this.started) return;
      this.started = user;
      untracked(() => {
        void this.load();
        void this.loadUnknown();
        void this.resume(user);
      });
    });
  }

  async load(): Promise<void> {
    try {
      this.mailbox.set(await this.api.mailbox());
    } catch {
      this.mailbox.set(null); // as without a mailbox: the message opens in the user's own mail app
    }
  }

  async loadUnknown(): Promise<void> {
    try {
      this.unknown.set(await this.api.unknownEmails());
    } catch {
      /* asked again after the next email and when the app opens */
    }
  }

  /** `seenContact`: what the user was already asked about a teammate, before this was written. */
  async send(email: Omit<EmailInput, keyof MessageAnswers>, seenContact?: string): Promise<SendOutcome> {
    this.remember(email);
    let answers: MessageAnswers = { ...NOTHING_YET, seenContact };
    for (;;) {
      try {
        const sent = await this.api.sendEmail({ ...email, ...answers });
        return this.settle(sent.status === EmailStatus.Sending ? await this.wait(email.key, sent) : sent);
      } catch (error) {
        const problem = toProblem(error);
        const answered = await this.ask(problem, answers);
        if (answered) {
          answers = answered;
          continue;
        }
        if (answered === null) {
          this.forget();
          return { done: false, message: 'Not sent.', again: true };
        }
        // Without an answer it may have been sent: only the server knows, and it knows by the key.
        if (isUnreachable(error) || problem.status >= 500 || problem.status === -1) return this.find(email.key);
        this.forget();
        const message = Object.values(problem.fields)[0] ?? problem.message;
        return { done: false, message, again: true, changed: problem.code === 'recipient_changed' };
      }
    }
  }

  /** Before copying a message or opening it in the user's own mail app: the same checks and questions as Send. */
  async check(message: MessageCheckInput, seenContact?: string): Promise<CheckOutcome> {
    let answers: MessageAnswers = { ...NOTHING_YET, seenContact };
    for (;;) {
      try {
        const { evenIfRecent: _, ...rest } = answers;
        return await this.api.checkMessage({ ...message, ...rest });
      } catch (error) {
        const problem = toProblem(error);
        const answered = await this.ask(problem, answers);
        if (answered) answers = answered;
        else return { message: answered === null ? 'Nothing was sent or copied.' : (Object.values(problem.fields)[0] ?? problem.message) };
      }
    }
  }

  /** Some refusals are only a question. The answers with a yes in them; null for a no; undefined when there is nothing to ask. */
  private async ask(problem: Problem, answers: MessageAnswers): Promise<MessageAnswers | null | undefined> {
    if (problem.code === 'emailed_recently' && problem.team) {
      if (problem.seen === answers.seenContact) return undefined;
      // Asked again only when a teammate did something new in the meantime.
      const yes = await this.confirm.ask({ title: problem.message, ...ANYWAY });
      return yes ? { ...answers, seenContact: problem.seen, evenIfRecent: answers.evenIfRecent || !!problem.when } : null;
    }
    const question = QUESTIONS[problem.code];
    if (!question || answers[question.answer]) return undefined;
    const yes = await this.confirm.ask({ title: problem.message, text: question.text, yes: question.yes, danger: false });
    return yes ? { ...answers, [question.answer]: true } : null;
  }

  /** "It was sent." */
  async wasSent(email: SentEmail): Promise<void> {
    await this.api.emailWasSent(email.id);
    await this.loadUnknown();
    this.toasts.show('Saved as sent.');
  }

  /** "Send again", for a message with an unknown outcome. */
  async sendAgain(email: SentEmail): Promise<void> {
    const key = crypto.randomUUID();
    this.remember({ key });
    let sent: SentEmail | undefined;
    let answers = NOTHING_YET;
    while (!sent) {
      try {
        sent = await this.api.sendEmailAgain(email.id, key, answers.seenContact);
      } catch (error) {
        const answered = await this.ask(toProblem(error), answers);
        if (answered) {
          answers = answered;
          continue;
        }
        if (!isUnreachable(error)) this.forget();
        await this.loadUnknown();
        if (answered === null) return;
        throw error;
      }
    }
    const outcome = await this.settle(sent.status === EmailStatus.Sending ? await this.wait(key, sent) : sent);
    if (!outcome.done) await this.reopen(sent, outcome.message);
  }

  private async settle(sent: SentEmail): Promise<SendOutcome> {
    if (sent.status === EmailStatus.Sending) return { done: false, message: NO_ANSWER, again: false };
    this.forget();
    if (sent.status === EmailStatus.Failed) return { done: false, message: `Not sent. ${sent.problem}`, again: true };
    await this.loadUnknown();
    if (sent.status === EmailStatus.Sent) this.toasts.show(this.demo.isOn ? `Demo: nothing was sent. Your message to ${sent.toName} is saved as if it was.` : (sent.notice ?? `Email sent to ${sent.toName}.`));
    return { done: true };
  }

  private async find(key: string): Promise<SendOutcome> {
    try {
      const sent = await this.api.emailByKey(key);
      this.api.refresh();
      return this.settle(sent.status === EmailStatus.Sending ? await this.wait(key, sent) : sent);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 404) {
        // It may still be about to arrive there, so the key stays the same.
        return { done: false, message: "Not sent: the server didn't get it. Try again.", again: false };
      }
      return { done: false, message: NO_ANSWER, again: false };
    }
  }

  /** The server finishes on its own, also when this page was reloaded in the middle. */
  private async wait(key: string, last: SentEmail): Promise<SentEmail> {
    for (let i = 0; i < POLLS && last.status === EmailStatus.Sending; i++) {
      await new Promise((resolve) => setTimeout(resolve, POLL_MS));
      try {
        last = await this.api.emailByKey(key);
      } catch {
        /* asked again in a second */
      }
    }
    this.api.refresh();
    return last;
  }

  /** After a reload in the middle of sending: says how it went, or brings the message back. */
  private async resume(user: string): Promise<void> {
    const kept = this.kept(user);
    if (!kept) return;
    let sent: SentEmail;
    try {
      sent = await this.api.emailByKey(kept.key);
    } catch (error) {
      if (error instanceof HttpErrorResponse && error.status === 404) {
        this.forget();
        if (kept.body) await this.open(kept, { subject: kept.subject ?? '', body: kept.body, problem: 'This was not sent yet: the page was closed first.', answersId: kept.answersId, key: kept.key });
      }
      return;
    }
    if (sent.status === EmailStatus.Sending) sent = await this.wait(kept.key, sent);
    else this.api.refresh(); // the page may have loaded its timeline just before the email was in it
    const outcome = await this.settle(sent);
    if (!outcome.done && sent.status === EmailStatus.Failed) await this.reopen(sent, outcome.message, kept.answersId);
  }

  private async reopen(sent: SentEmail, problem: string, answersId?: string): Promise<void> {
    try {
      const { subject, body } = await this.api.emailText(sent.id);
      await this.open(sent, { subject, body, problem, answersId });
    } catch {
      this.toasts.show(problem, undefined, { stay: true });
    }
  }

  private async open(who: { companyId?: string | null; personId?: string | null }, unsent: UnsentEmail): Promise<void> {
    try {
      const person = who.personId ? await this.api.person(who.personId) : null;
      const companyId = who.companyId ?? person?.companyId;
      if (companyId) this.messages.forCompany((await this.api.company(companyId)).company, { person, unsent });
      else if (person) this.messages.forPerson(person, unsent);
    } catch (error) {
      this.toasts.failed(error);
    }
  }

  private remember(email: Partial<EmailInput> & { key: string }): void {
    const user = this.account.me()?.userId;
    if (user) this.browser.writeTab(UNSENT_EMAIL, JSON.stringify({ ...email, user }));
  }

  private forget(): void {
    this.browser.writeTab(UNSENT_EMAIL, null);
  }

  private kept(user: string): (Partial<EmailInput> & { key: string }) | null {
    try {
      const kept = JSON.parse(this.browser.readTab(UNSENT_EMAIL) ?? 'null');
      return kept?.user === user && kept.key ? kept : null;
    } catch {
      return null;
    }
  }
}
