import { Component, inject, input } from '@angular/core';
import { HelpService } from '../core/help.service';

/** Why the AI can't be used, and how to change that. The answer opens in the side panel: nothing typed is lost. */
@Component({
  selector: 'bd-ai-off',
  template: `<p class="bd-muted bd-small">{{ why() }}</p> <button type="button" class="bd-btn bd-btn--quiet" (click)="help.open({ kind: 'topic', key: 'turning-on-the-ai' })">How do I turn it on?</button>`,
  styles: `
    :host { display: flex; flex-wrap: wrap; align-items: center; gap: 0 var(--space-1); min-width: 0; }
    .bd-btn { padding: 0 var(--space-2); font-size: 14px; }
  `,
})
export class AiOff {
  protected readonly help = inject(HelpService);
  readonly why = input.required<string>();
}
