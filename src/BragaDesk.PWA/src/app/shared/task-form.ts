import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { dueLabel } from '../core/dates';
import { FormState } from '../core/form-state';
import { TaskFormService } from '../core/task-form.service';
import { ToastService } from '../core/toast.service';
import { Modal } from './modal';
import { Found, Picked, RecordPicker } from './record-picker';
import { WhoDoes } from './team';

/** "Add a task": what, when, and who if it is about somebody. */
@Component({
  selector: 'bd-task-form',
  imports: [FormsModule, Modal, RecordPicker, WhoDoes],
  template: `
    <bd-modal #window heading="Add a task" help="add-task" (closed)="tasks.close()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <label class="bd-field"><span>What to do <span class="bd-req">(required)</span></span>
          <input class="bd-input" name="title" autocomplete="off" placeholder="Renew the business license" [attr.aria-invalid]="!!form.errors()['title']" [(ngModel)]="title" />
          @if (form.errors()['title']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <label class="bd-field"><span>When <span class="bd-req">(required)</span></span>
          <input class="bd-input" type="date" name="dueOn" [attr.aria-invalid]="!!form.errors()['dueOn']" [(ngModel)]="dueOn" />
          @if (form.errors()['dueOn']; as m) { <span class="bd-error">{{ m }}</span> }
          <span class="bd-muted bd-small">It shows up on Today on that day.</span></label>
        <bd-who-does [(value)]="whose" />
        <p class="bd-small">Is it about somebody? If not, leave these empty.</p>
        <div class="bd-form-grid">
          <bd-record-picker kind="companies" label="Company" [value]="company()" (valueChange)="pickCompany($event)" />
          <bd-record-picker kind="people" label="Person" [(value)]="person" (picked)="pickPerson($event)" />
        </div>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save task</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class TaskForm {
  private readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly toasts = inject(ToastService);
  private readonly router = inject(Router);
  protected readonly tasks = inject(TaskFormService);
  protected readonly form = new FormState();
  protected readonly title = signal('');
  protected readonly dueOn = signal(this.account.today());
  protected readonly whose = signal(this.account.me()?.userId ?? '');
  protected readonly company = signal<Picked | null>(this.tasks.about()?.company ?? null);
  protected readonly person = signal<Picked | null>(this.tasks.about()?.person ?? null);

  protected pickPerson(found: Found): void {
    this.company.set(found.companyId ? { id: found.companyId, name: found.companyName ?? '' } : null);
  }

  /** Another company, or none: the person belongs to the first one. */
  protected pickCompany(company: Picked | null): void {
    this.company.set(company);
    this.person.set(null);
  }

  protected async save(): Promise<void> {
    const errors: Record<string, string> = {};
    if (!this.title().trim()) errors['title'] = 'Write what there is to do.';
    if (!this.dueOn()) errors['dueOn'] = 'Choose the day.';
    if (Object.keys(errors).length) return this.form.refuse(errors);
    await this.form.run(async () => {
      const task = await this.api.createTask({
        title: this.title(), dueOn: this.dueOn(), companyId: this.company()?.id, personId: this.person()?.id, ...(this.account.isTeam() ? { assignedToUserId: this.whose() } : {}),
      });
      const due = dueLabel(task.dueOn, this.account.today());
      const teammate = this.whose() === this.account.me()?.userId ? null : this.account.nameOf(this.whose());
      const here = this.router.url.split(/[?#]/)[0] === '/' ? 'here' : 'on Today';
      this.toasts.show(teammate ? `Task saved. ${teammate} sees it on Today${due.urgent ? '' : due.text === 'Tomorrow' ? ' tomorrow' : ` on ${due.text}`}.` : `Task saved. ${due.urgent ? "It's in your list." : due.text === 'Tomorrow' ? `You'll see it ${here} tomorrow.` : `You'll see it ${here} on ${due.text}.`}`);
      this.tasks.close();
    });
  }
}
