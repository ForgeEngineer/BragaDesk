import { Component, inject, signal } from '@angular/core';
import { EmailService } from '../core/email.service';
import { SentEmail } from '../core/models';
import { toProblem } from '../core/problem';

/** Emails that may or may not have gone out. Only the user can find out, so this stays until they say. */
@Component({
  selector: 'bd-unknown-emails',
  template: `
    @for (email of emails.unknown(); track email.id) {
      <section class="bd-card" role="alert" [attr.aria-labelledby]="'unknown-' + email.id">
        <h2 [id]="'unknown-' + email.id">Was this email sent?</h2>
        <p class="bd-break">To {{ email.toName }} ({{ email.toAddress }}): “{{ email.subject }}”</p>
        <p>The connection was lost at the last moment, so we don't know. Look in the Sent folder of your mailbox, then choose:</p>
        @if (error()?.id === email.id) { <p class="bd-error">{{ error()!.message }}</p> }
        <div class="bd-actions">
          <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" (click)="settle(email, false)">It was sent</button>
          <button type="button" class="bd-btn" [disabled]="busy()" (click)="settle(email, true)">Send again</button>
        </div>
      </section>
    }
  `,
  styles: `
    :host { display: grid; gap: var(--space-3); max-width: 860px; }
    :host:not(:empty) { margin-bottom: var(--space-4); }
    :host:not(:has(section)) { display: none; }
    section { display: grid; gap: var(--space-2); border-color: var(--urgent); }
    h2 { font-size: 18px; }
  `,
})
export class UnknownEmails {
  protected readonly emails = inject(EmailService);
  protected readonly busy = signal(false);
  protected readonly error = signal<{ id: string; message: string } | null>(null);

  protected async settle(email: SentEmail, again: boolean): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set(null);
    try {
      await (again ? this.emails.sendAgain(email) : this.emails.wasSent(email));
    } catch (error) {
      this.error.set({ id: email.id, message: toProblem(error).message });
    } finally {
      this.busy.set(false);
    }
  }
}
