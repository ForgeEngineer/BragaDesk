import { Injectable, inject, signal } from '@angular/core';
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
  readonly choice = signal<EmailChoice | null>(null);

  async press(method: ContactMethod, write: () => void, log: () => void): Promise<void> {
    if (!this.emails.mailbox()) await this.emails.load(); // pressed before it was known
    if (this.emails.connected()) write();
    else this.choice.set({ method, log });
  }
}
