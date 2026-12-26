import { Component, computed, inject, input, output, signal } from '@angular/core';
import { AccountService } from '../core/account.service';
import { dueLabel } from '../core/dates';
import { linkify } from '../core/links';
import { NextStep } from '../core/models';
import { Problem } from '../core/problem';
import { Icon } from './icon';

/** "Next: Send the quote · Tomorrow" */
@Component({
  selector: 'bd-next-step',
  template: `
    @if (step(); as s) {
      <span class="bd-break">Next: {{ s.title }} · <span [class.bd-urgent]="due().urgent">{{ due().text }}</span></span>
    } @else {
      <span class="bd-muted">No next step yet</span>
    }
  `,
})
export class NextStepText {
  private readonly account = inject(AccountService);
  readonly step = input.required<NextStep | null>();
  protected readonly due = computed(() => dueLabel(this.step()?.dueOn ?? null, this.account.today()));
}

/** Text with clickable web addresses; a long one shows its first lines and "Show more". */
@Component({
  selector: 'bd-long-text',
  template: `
    <p class="bd-break" [class.short]="long() && !open()">@for (part of parts(); track $index) {@if (part.href) {<a [href]="part.href" target="_blank" rel="noopener noreferrer">{{ part.text }}</a>} @else {{{ part.text }}}}</p>
    @if (long()) {
      <button type="button" class="bd-btn bd-btn--quiet" [attr.aria-expanded]="open()" (click)="open.set(!open())">{{ open() ? 'Show less' : 'Show more' }}</button>
    }
  `,
  styles: `
    p { white-space: pre-wrap; }
    .short { display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 4; line-clamp: 4; overflow: hidden; }
    .bd-btn { margin-left: calc(-1 * var(--space-3)); }
  `,
})
export class LongText {
  readonly text = input.required<string>();
  protected readonly open = signal(false);
  protected readonly parts = computed(() => linkify(this.text()));
  protected readonly long = computed(() => this.text().length > 280 || this.text().split('\n').length > 4);
}

@Component({
  selector: 'bd-problem',
  template: `
    <div class="bd-card" role="alert">
      <p>{{ problem().message }}</p>
      <button type="button" class="bd-btn bd-btn--main" (click)="retry.emit()">Try again</button>
    </div>
  `,
  styles: `.bd-card { display: grid; gap: var(--space-3); justify-items: start; }`,
})
export class ProblemCard {
  readonly problem = input.required<Problem>();
  readonly retry = output<void>();
}

@Component({
  selector: 'bd-skeletons',
  template: `<div class="bd-stack bd-stack--tight" role="status" aria-label="Loading">@for (i of rows(); track i) { <div class="bd-skeleton"></div> }</div>`,
})
export class Skeletons {
  readonly count = input(4);
  protected readonly rows = computed(() => Array.from({ length: this.count() }, (_, i) => i));
}

@Component({
  selector: 'bd-pager',
  imports: [Icon],
  template: `
    @if (total() > size()) {
      <nav class="bd-actions" aria-label="Pages">
        <button type="button" class="bd-btn" [disabled]="page() <= 1" (click)="go.emit(page() - 1)"><bd-icon name="left" [size]="18" /> Previous</button>
        <span class="bd-muted bd-small">{{ from().toLocaleString('en-US') }}–{{ to().toLocaleString('en-US') }} of {{ total().toLocaleString('en-US') }}</span>
        <button type="button" class="bd-btn" [disabled]="to() >= total()" (click)="go.emit(page() + 1)">Next <bd-icon name="right" [size]="18" /></button>
      </nav>
    }
  `,
  styles: `nav { align-items: center; justify-content: space-between; }`,
})
export class Pager {
  readonly page = input.required<number>();
  readonly size = input.required<number>();
  readonly total = input.required<number>();
  readonly go = output<number>();
  protected readonly from = computed(() => (this.page() - 1) * this.size() + 1);
  protected readonly to = computed(() => Math.min(this.page() * this.size(), this.total()));
}
