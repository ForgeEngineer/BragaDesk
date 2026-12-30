import { Component, inject } from '@angular/core';
import { ReplyService } from '../core/reply.service';
import { Icon } from './icon';

/** "Check mail": under the logo on a computer, an icon in the top bar on a phone. What it finds is said by a message on the screen. */
@Component({
  selector: 'bd-check-mail',
  imports: [Icon],
  template: `
    <button type="button" class="bd-btn" aria-label="Check mail" title="Look for new replies in your mailbox" [attr.aria-disabled]="replies.checking()" (click)="replies.checkMail()">
      <bd-icon name="refresh" [class.turning]="replies.checking()" /><span class="word">Check mail</span></button>
    <span class="sr-only" role="status">{{ replies.checking() ? 'Checking your mail…' : '' }}</span>
  `,
  styles: `
    :host { display: block; position: relative; }
    .turning { animation: turn 1s linear infinite; }
    @keyframes turn { to { transform: rotate(360deg); } }
    @media (max-width: 899px) { .word { display: none; } .bd-btn { width: var(--tap); padding: 0; border-color: transparent; background: transparent; color: var(--accent); } }
    @media (min-width: 900px) { .bd-btn { width: 100%; } }
  `,
})
export class CheckMail {
  protected readonly replies = inject(ReplyService);
}
