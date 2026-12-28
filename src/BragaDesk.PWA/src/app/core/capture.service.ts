import { DestroyRef, Injectable, effect, inject, signal, untracked } from '@angular/core';
import { AccountService } from './account.service';
import { AiService } from './ai.service';
import { Api } from './api';
import { UNSAVED_TEXT } from './auth.service';
import { Browser } from './browser';
import { LogService } from './log.service';
import { CaptureProposal, Contact } from './models';
import { toProblem } from './problem';

/**
 * "What happened?" in one's own words. The text is kept (also over a reload) until it is saved: whatever the AI does, it is
 * never lost. When the AI is off, fails or is at its limit, the normal form opens with the text in it.
 */
@Injectable({ providedIn: 'root' })
export class CaptureService {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly ai = inject(AiService);
  private readonly browser = inject(Browser);
  private readonly logs = inject(LogService);

  readonly text = signal('');
  /** The contact whose page is on screen. */
  readonly here = signal<Contact | null>(null);
  /** Already chosen for this text. */
  readonly about = signal<Contact | null>(null);
  readonly step = signal<'closed' | 'write' | 'review'>('closed');
  readonly proposal = signal<CaptureProposal | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  private run = 0;

  constructor() {
    // Bound to the user: somebody else who signs in in this tab never sees it.
    effect(() => {
      const user = this.account.me()?.userId;
      if (!user) return;
      untracked(() => {
        const [owner, ...text] = (this.browser.readTab(UNSAVED_TEXT) ?? '').split('\n');
        if (owner === user && !this.text()) this.text.set(text.join('\n'));
      });
    });
    effect(() => {
      const [user, text] = [this.account.me()?.userId, this.text()];
      if (user) this.browser.writeTab(UNSAVED_TEXT, text.trim() ? `${user}\n${text}` : null);
    });
  }

  /** From the header: about the contact on screen, if there is one. */
  open(): void {
    this.error.set('');
    this.about.set(this.here());
    this.step.set('write');
  }

  /** One of the prepared sentences of the demo. */
  async tryExample(text: string): Promise<void> {
    if (this.busy()) return;
    this.text.set(text);
    await this.read(null);
  }

  /** Reads the text. `about`: null when it was typed on Today. */
  async read(about: Contact | null): Promise<void> {
    if (this.busy()) return;
    const text = this.text().trim();
    if (!text) return this.error.set('Write a few words about what happened.');
    this.error.set('');
    this.about.set(about);

    const mine = ++this.run;
    this.busy.set(true);
    await this.ai.known(); // Continue can be pressed before we know whether the AI is on
    if (mine !== this.run) return;
    const off = this.ai.offBecause();
    if (off) return this.useForm(off);
    const examples = this.ai.examples();
    if (examples.length && !examples.includes(text)) return this.useForm('In this demo the AI knows only its examples. Here is the normal form, with your text in it.');

    try {
      const proposal = await this.api.proposeCapture({ text, ...(about?.personId ? { personId: about.personId } : about?.companyId ? { companyId: about.companyId } : {}) });
      if (mine !== this.run) return;
      if (proposal.otherCustomers.length) {
        this.error.set(`This is about more than one customer: ${list(proposal.otherCustomers)}. Please log one at a time.`);
        return;
      }
      this.proposal.set(proposal);
      this.step.set('review');
    } catch (error) {
      if (mine !== this.run) return;
      const problem = toProblem(error);
      if (problem.status === 422) this.error.set(Object.values(problem.fields)[0] ?? problem.message);
      else this.useForm(problem.message);
    } finally {
      if (mine === this.run) this.busy.set(false);
      void this.ai.load(); // it cost something, or it is at its limit now
    }
  }

  /** The normal form, with the text in it. */
  useForm(note: string): void {
    const about = this.about();
    this.close();
    this.logs.forText(this.text().trim(), about, { note, keep: (text) => this.text.set(text), saved: () => this.text.set('') });
  }

  back(): void {
    this.proposal.set(null);
    this.step.set('write');
  }

  /** The text stays. */
  close(): void {
    this.run++;
    this.busy.set(false);
    this.proposal.set(null);
    this.error.set('');
    this.step.set('closed');
  }

  saved(): void {
    this.text.set('');
    this.close();
  }
}

const list = (names: readonly string[]): string => new Intl.ListFormat('en-US').format(names);

/** Says whose page is on screen, for as long as it is. */
export function captureHere(contact: () => Contact | null): void {
  const capture = inject(CaptureService);
  effect(() => capture.here.set(contact()));
  inject(DestroyRef).onDestroy(() => capture.here.set(null));
}
