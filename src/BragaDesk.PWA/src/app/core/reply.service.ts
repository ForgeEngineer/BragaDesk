import { DestroyRef, Injectable, computed, effect, inject, signal, untracked } from '@angular/core';
import { AccountService } from './account.service';
import { Api } from './api';
import { Browser } from './browser';
import { DemoService } from './demo.service';
import { EmailService } from './email.service';
import { MessageService } from './message.service';
import { MailKind, Reply, ReplyNews } from './models';
import { ToastService } from './toast.service';

const LOOK_MS = 10_000;
/** A page nobody sees asks less often, and only when it may show a notification. */
const LOOK_HIDDEN_MS = 60_000;
const NOTIFY = 'bd-notify';

/** "Odette at Cobblewick" */
export const whoWrote = (n: Pick<ReplyNews, 'name' | 'companyName'>): string => (n.companyName && n.companyName !== n.name ? `${n.name} at ${n.companyName}` : n.name);

/** One sentence, without anything they wrote. */
export function newsText(n: ReplyNews): string {
  if (n.optedOut) return `${whoWrote(n)} said no thanks. Marked Do not contact.`;
  if (n.kind !== MailKind.Undelivered) return `${whoWrote(n)} replied`;
  return n.addressFails ? `Your email to ${whoWrote(n)} came back: this address doesn't work` : `Your email to ${whoWrote(n)} didn't arrive`;
}

/** "1 new reply", "2 new replies"; "messages" when one of them is no reply, such as an email that came back. */
export function countNews(found: Pick<ReplyNews, 'kind'>[]): string {
  const [one, many] = found.every((n) => n.kind === MailKind.Reply) ? ['reply', 'replies'] : ['message', 'messages'];
  return `${found.length} new ${found.length === 1 ? one : many}`;
}

export const answerSubject = (subject: string): string => (/^\s*(re|rv|aw|sv)\s*:/i.test(subject) ? subject.trim() : `Re: ${subject}`.trim());

/** Messages the server found in the user's mailbox: tells about new ones wherever the user is, and opens them. */
@Injectable({ providedIn: 'root' })
export class ReplyService {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly browser = inject(Browser);
  private readonly emails = inject(EmailService);
  private readonly demo = inject(DemoService);
  private readonly messages = inject(MessageService);
  private readonly toasts = inject(ToastService);

  /** Not seen yet, or waiting for an answer. */
  readonly unseen = signal(0);
  readonly news = signal<ReplyNews[]>([]);
  /** The message in the window. */
  readonly opened = signal<string | null>(null);
  /** The ones after it, when several were opened together. */
  readonly waiting = signal<string[]>([]);
  /** There is a mailbox to look in. A pretend one gets no replies. */
  readonly canCheck = computed(() => !this.demo.isOn && !!this.emails.mailbox()?.readsReplies);
  /** "Check mail" or "Check now" is running, wherever it was pressed. */
  readonly checking = signal(false);
  readonly notifies = signal(this.browser.read(NOTIFY) === '1' && 'Notification' in window && Notification.permission === 'granted');

  private user = '';
  private known: Set<string> | null = null;
  /** The notices on the screen, by message. */
  private readonly told = new Map<string, number>();
  private last = Date.now();
  private run = 0;
  /** "Check mail" says what it found in one message, so nothing else does. */
  private quiet = false;

  constructor() {
    effect(() => {
      this.api.changes();
      const user = this.account.me()?.userId ?? '';
      if (user !== this.user) [this.user, this.known] = [user, null];
      if (user) untracked(() => void this.look(false));
    });
    const timer = setInterval(() => {
      if (!this.user || !this.emails.mailbox()?.readsReplies) return;
      const wait = document.hidden ? LOOK_HIDDEN_MS : LOOK_MS;
      if ((!document.hidden || this.notifies()) && Date.now() - this.last >= wait - 100) void this.look(true);
    }, LOOK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** `alone`: nobody did anything here, so what is on the screen has to be loaded again when something is new. */
  private async look(alone: boolean): Promise<void> {
    const mine = ++this.run;
    this.last = Date.now();
    let found;
    try {
      found = await this.api.replyNews();
    } catch {
      return; // asked again in a moment
    }
    if (mine !== this.run) return;
    const before = this.known;
    const changed = alone && JSON.stringify(found.items) !== JSON.stringify(this.news());
    this.unseen.set(found.unseen);
    this.news.set(found.items);
    this.known = new Set([...(before ?? []), ...found.items.map((n) => n.id)]);
    for (const [id, toast] of this.told) {
      if (found.items.some((n) => n.id === id && !n.isSeen)) continue;
      this.told.delete(id); // read, or answered, some other way
      if (![...this.told.values()].includes(toast)) this.toasts.dismiss(toast);
    }
    // What was there already when the app opened is in the menu's number, not in a row of messages.
    if (before && !this.quiet) for (const n of found.items.filter((n) => !before.has(n.id) && !n.isSeen).slice(0, 3).reverse()) this.tell(n);
    if (changed) this.api.refresh();
  }

  /** Looks in the mailbox right away. Says what it found; '' when it did not work, which the mailbox itself explains. */
  async checkNow(): Promise<string> {
    if (this.checking()) return '';
    this.checking.set(true);
    const before = new Set([...(this.known ?? []), ...this.news().map((n) => n.id)]);
    try {
      const box = await this.api.checkMailbox(); // what is on the screen loads again after it
      this.emails.mailbox.set(box);
      if (box.checkProblem) return '';
      const found = (await this.api.replyNews()).items.filter((n) => !before.has(n.id));
      return found.length ? countNews(found) : 'No new replies';
    } catch (error) {
      this.toasts.failed(error);
      return '';
    } finally {
      this.checking.set(false);
    }
  }

  /** The button in the menu: looks right away, and says what came in, that nothing did, or what went wrong. */
  async checkMail(): Promise<void> {
    if (this.checking()) return;
    this.checking.set(true);
    this.quiet = true;
    const before = new Set([...(this.known ?? []), ...this.news().map((n) => n.id)]);
    try {
      const box = await this.api.checkMailbox();
      this.emails.mailbox.set(box);
      if (box.checkProblem) return this.toasts.problem(box.checkProblem);
      const { items } = await this.api.replyNews();
      const found = items.filter((n) => !before.has(n.id) && !n.isSeen);
      this.known = new Set([...before, ...(this.known ?? []), ...items.map((n) => n.id)]);
      // Somebody said no: that changed something, so it has a message of its own with "Undo".
      found.filter((n) => n.optedOut).forEach((n) => this.tell(n));
      const others = found.filter((n) => !n.optedOut);
      if (others.length) {
        const ids = others.map((n) => n.id);
        const toast = this.toasts.show('', { label: countNews(others), run: () => this.openAll(ids) }, { stay: true });
        ids.forEach((id) => this.told.set(id, toast));
      } else if (!found.length) this.toasts.show('Nothing new');
    } catch (error) {
      this.toasts.failed(error);
    } finally {
      this.quiet = false;
      this.checking.set(false);
    }
  }

  private tell(n: ReplyNews): void {
    const action = n.optedOut ? { label: 'Undo', run: () => void this.undo(n.id) } : { label: 'Open', run: () => this.open(n.id) };
    this.told.set(n.id, this.toasts.show(newsText(n), action, { stay: true }));
    if (!this.notifies() || !document.hidden) return;
    try {
      const shown = new Notification(newsText(n), { tag: n.id });
      shown.onclick = () => {
        window.focus();
        this.open(n.id);
        shown.close();
      };
    } catch {
      /* some phones only allow this from a service worker */
    }
  }

  open(id: string): void {
    this.openAll([id]);
  }

  /** In a window over the page, one after the other: the page stays as it is, with whatever was typed on it. */
  openAll([first, ...others]: string[]): void {
    this.waiting.set(others);
    this.opened.set(first);
  }

  close(): void {
    this.waiting.set([]);
    this.opened.set(null);
  }

  /** Turns browser notifications on or off. An explanation when the browser says no. */
  async setNotifies(on: boolean): Promise<string> {
    if (on) {
      if (!('Notification' in window)) return "This browser can't show notifications.";
      if ((await Notification.requestPermission()) !== 'granted') return 'Your browser blocks notifications for this page. Allow them in its settings first.';
    }
    this.browser.write(NOTIFY, on ? '1' : null);
    this.notifies.set(on);
    return '';
  }

  /** "Got it", without opening it. */
  async seen(id: string): Promise<void> {
    try {
      await this.api.seeReply(id);
    } catch (error) {
      this.toasts.failed(error);
    }
  }

  async undo(id: string): Promise<void> {
    try {
      const { about } = await this.api.undoReplyOptOut(id);
      this.toasts.show(`${about.companyName ?? about.name} can be contacted again.`);
    } catch (error) {
      this.toasts.failed(error);
    }
  }

  /** "Reply": Write message, in the same conversation. */
  async answer(reply: Reply | string): Promise<void> {
    try {
      const { about } = typeof reply === 'string' ? await this.api.reply(reply) : reply;
      const unsent = { subject: answerSubject(about.subject), body: '', problem: '', answersId: about.id };
      const person = about.personId ? await this.api.person(about.personId) : null;
      if (about.companyId) this.messages.forCompany((await this.api.company(about.companyId)).company, { person, personId: about.personId ?? '', unsent });
      else if (person) this.messages.forPerson(person, unsent);
      this.close();
    } catch (error) {
      this.toasts.failed(error);
    }
  }
}
