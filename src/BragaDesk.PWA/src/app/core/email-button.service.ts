import { Injectable, inject, signal } from '@angular/core';
import { ContactGuardService, ContactTarget } from './contact-guard.service';
import { DemoService } from './demo.service';
import { EmailService } from './email.service';
import { ContactMethod } from './links';

/** Someone to email while no mailbox is connected: the user decides how. */
export interface EmailChoice {
  method: ContactMethod;
  /** After it opened in the user's own mail app: "What happened?" */
  log: () => void;
}

/**
 * The Email button. With a mailbox connected it opens "Write message", never the user's mail app. Without one it first says so,
 * and offers both ways.
 */
@Injectable({ providedIn: 'root' })
export class EmailButtonService {
  private readonly emails = inject(EmailService);
  private readonly demo = inject(DemoService);
  private readonly guard = inject(ContactGuardService);
  readonly choice = signal<EmailChoice | null>(null);

  async press(who: ContactTarget, method: ContactMethod, write: () => void, log: () => void): Promise<void> {
    if (!this.emails.mailbox()) await this.emails.load(); // pressed before it was known
    if (this.emails.connected() || this.demo.isOn) write(); // "Write message" asks about teammates itself
    else this.guard.before(who, () => this.choice.set({ method, log }));
  }
}
