import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { Api, RecordKind } from '../core/api';
import { formatDate, todayIn } from '../core/dates';
import { FormState } from '../core/form-state';
import { live } from '../core/live';
import { ToastService } from '../core/toast.service';
import { ProblemCard, Skeletons } from './bits';
import { Hint } from './help';
import { Icon } from './icon';

/** "What you noticed": the user's own sentence for {Observation} in a message. For a company, or a person without one. */
@Component({
  selector: 'bd-observation-card',
  imports: [FormsModule, Hint, Icon, ProblemCard, Skeletons],
  template: `
    <section class="bd-card" aria-label="What you noticed">
      <div class="bd-card__head"><span class="bd-with-hint"><h2>What you noticed</h2><bd-hint about="noticed" /></span>
        @if (!editing() && about.data()?.text) { <button type="button" class="bd-btn" aria-label="Edit what you noticed" (click)="edit()"><bd-icon name="edit" [size]="18" /> Edit</button> }</div>
      @if (about.data(); as o) {
        @if (editing()) {
          <form class="bd-stack" (ngSubmit)="save()" novalidate>
            <label class="bd-field"><span>{{ question() }}</span>
              <textarea class="bd-input" name="observation" rows="3" aria-describedby="noticed-help" [attr.maxlength]="o.maxLength" [attr.aria-invalid]="!!form.errors()['text']" [(ngModel)]="text"></textarea>
              <span class="bd-muted bd-small" id="noticed-help">One or two sentences. They go into your messages exactly as you write them.</span>
              @if (form.errors()['text']; as m) { <span class="bd-error">{{ m }}</span> }</label>
            @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
            <div class="bd-actions">
              <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save</button>
              <button type="button" class="bd-btn" (click)="editing.set(false)">Cancel</button>
            </div>
          </form>
        } @else if (o.text) {
          <p class="bd-break">{{ o.text }}</p>
          <p class="bd-muted bd-small">Written {{ day(o.writtenUtc!) }}. {{ o.usedNote ?? 'Not used in a message yet.' }}</p>
        } @else {
          <p class="bd-muted">Nothing yet. Write one thing you saw about them. Your first email starts with it.</p>
          <button type="button" class="bd-btn" (click)="edit()"><bd-icon name="plus" [size]="18" /> Write what you noticed</button>
        }
      } @else if (about.problem(); as problem) { <bd-problem [problem]="problem" (retry)="about.reload()" /> }
      @else { <bd-skeletons [count]="1" /> }
    </section>
  `,
  styles: `section { display: grid; gap: var(--space-3); justify-items: start; } .bd-card__head, form { width: 100%; }`,
})
export class ObservationCard {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly toasts = inject(ToastService);
  readonly kind = input.required<RecordKind>();
  readonly id = input.required<string>();

  protected readonly about = live(() => `observation ${this.kind()} ${this.id()}`, () => this.api.observation(this.kind(), this.id()), { fresh: true });
  protected readonly question = computed(() => `What did you notice about this ${this.kind() === 'companies' ? 'company' : 'person'}?`);
  protected readonly form = new FormState();
  protected readonly editing = signal(false);
  protected readonly text = signal('');
  protected day = (utc: string): string => formatDate(todayIn(this.account.timeZone(), new Date(utc)), this.account.today());

  protected edit(): void {
    this.text.set(this.about.data()?.text ?? '');
    this.editing.set(true);
  }

  protected async save(): Promise<void> {
    if (!(await this.form.run(() => this.api.writeObservation(this.kind(), this.id(), this.text())))) return;
    this.editing.set(false);
    this.toasts.show('Saved.');
  }
}
