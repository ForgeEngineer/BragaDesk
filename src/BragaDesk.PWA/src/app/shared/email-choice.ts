import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { EmailButtonService, EmailChoice } from '../core/email-button.service';
import { Modal } from './modal';

/** "Email" without a connected mailbox. The shell hosts it once. */
@Component({
  selector: 'bd-email-choice',
  imports: [Modal],
  template: `
    @if (button.choice(); as c) {
      <bd-modal [heading]="'Email ' + c.method.who" help="email-choice" (closed)="button.choice.set(null)">
        <p>Connect your mailbox in Settings, or open this in your own email app.</p>
        <p class="bd-muted bd-small">With your mailbox connected you write and send from here, and the replies show up here too.</p>
        <div class="bd-actions bd-dialog__foot">
          <button type="button" class="bd-btn bd-btn--main" (click)="connect()">Connect my mailbox</button>
          <a class="bd-btn" [href]="c.method.href" (click)="own(c)">Open in my email app</a>
        </div>
      </bd-modal>
    }
  `,
})
export class EmailChoiceWindow {
  protected readonly button = inject(EmailButtonService);
  private readonly router = inject(Router);

  protected connect(): void {
    this.button.choice.set(null);
    void this.router.navigate(['/settings'], { fragment: 'emailAddress' });
  }

  protected own(choice: EmailChoice): void {
    this.button.choice.set(null);
    choice.log();
  }
}
