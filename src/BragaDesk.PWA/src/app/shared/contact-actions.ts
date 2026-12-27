import { Component, inject, input, output } from '@angular/core';
import { ContactGuardService, ContactTarget } from '../core/contact-guard.service';
import { EmailButtonService } from '../core/email-button.service';
import { ContactMethod, ContactMethods } from '../core/links';
import { ActivityType } from '../core/models';
import { Icon } from './icon';

export interface Contacted {
  type: ActivityType;
  personId?: string;
}

/**
 * One-tap Call, Email and LinkedIn; only what exists is shown. Using one also emits `contacted`, so the page can offer
 * to log it. Email is different: with a mailbox connected it emits `write`, for "Write message" (see EmailButtonService).
 * Do not contact: the buttons are off and say why.
 */
@Component({
  selector: 'bd-contact-actions',
  imports: [Icon],
  template: `
    @for (b of buttons(); track b.label) {
      @if (doNotContact()) {
        <button type="button" class="bd-btn" disabled [attr.aria-label]="b.label + ': off, marked Do not contact'" title="Marked Do not contact"><bd-icon [name]="b.icon" /><span class="word">{{ b.label }}</span></button>
      } @else if (b.type === email) {
        <button type="button" class="bd-btn" [class.bd-btn--main]="b.type === main()" [attr.aria-label]="b.label + ' ' + b.method.who" [title]="b.method.who + ': ' + b.method.value"
          (click)="press(b.method)"><bd-icon [name]="b.icon" /><span class="word">{{ b.label }}</span></button>
      } @else {
        <a class="bd-btn" [class.bd-btn--main]="b.type === main()" [href]="b.method.href" [attr.target]="b.external ? '_blank' : null" [attr.rel]="b.external ? 'noopener noreferrer' : null"
          [attr.aria-label]="b.label + ' ' + b.method.who" [title]="b.method.who + ': ' + b.method.value"
          (click)="follow($event, b.type, b.method)"><bd-icon [name]="b.icon" /><span class="word">{{ b.label }}</span></a>
      }
    }
  `,
  styles: `
    :host { display: contents; }
    @media (max-width: 599px) {
      :host(.compact) .word { display: none; }
      :host(.compact) .bd-btn { padding: 0; }
    }
  `,
})
export class ContactActions {
  /** Whom the buttons are about, for the question about teammates. */
  readonly who = input.required<ContactTarget>();
  readonly methods = input.required<ContactMethods>();
  readonly doNotContact = input.required<boolean>();
  /** The one that stands out, if any. It comes first. */
  readonly main = input<ActivityType | null>(null);
  readonly contacted = output<Contacted>();
  /** Write to them from here. The person whose address it is; none: the company's own. */
  readonly write = output<string | undefined>();
  protected readonly email = ActivityType.Email;
  private readonly emails = inject(EmailButtonService);
  private readonly guard = inject(ContactGuardService);
  private target = (method: ContactMethod): ContactTarget => ({ ...this.who(), ...(method.personId ? { personId: method.personId } : {}) });
  protected follow(event: Event, type: ActivityType, method: ContactMethod): void {
    this.guard.follow(event, this.target(method), () => this.contacted.emit({ type, personId: method.personId }));
  }
  protected press(method: ContactMethod): void {
    void this.emails.press(this.target(method), method, () => this.write.emit(method.personId), () => this.contacted.emit({ type: ActivityType.Email, personId: method.personId }));
  }

  protected buttons() {
    const { phone, email, linkedIn } = this.methods();
    return [
      { label: 'Call', icon: 'phone' as const, type: ActivityType.Call, method: phone, external: false },
      { label: 'Email', icon: 'mail' as const, type: ActivityType.Email, method: email, external: false },
      { label: 'LinkedIn', icon: 'linkedin' as const, type: ActivityType.LinkedIn, method: linkedIn, external: true },
    ].filter((b): b is typeof b & { method: ContactMethod } => b.method !== null)
      .sort((a, b) => Number(b.type === this.main()) - Number(a.type === this.main()));
  }
}
