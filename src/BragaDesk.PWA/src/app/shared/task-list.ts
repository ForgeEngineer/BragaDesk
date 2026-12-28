import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { addDays, dueLabel } from '../core/dates';
import { TaskItem } from '../core/models';
import { toProblem } from '../core/problem';
import { whoDoes } from '../core/team';
import { ToastService } from '../core/toast.service';
import { Menu } from './menu';
import { Modal } from './modal';
import { WhoDoes } from './team';

/** Tasks with everything one can do to them. `snooze`: the Today variant, with quick postponing and links to who it is about. */
@Component({
  selector: 'bd-task-list',
  imports: [FormsModule, Menu, Modal, RouterLink, WhoDoes],
  template: `
    <ul class="bd-divided">
      @for (task of tasks(); track task.id) {
        <li [class.done]="task.isCompleted">
          <div class="what">
            <p class="bd-break title">{{ task.title }}</p>
            <p class="bd-small bd-muted bd-break">
              @if (task.isCompleted) { {{ whose(task) }} } @else { <span [class.bd-urgent]="due(task).urgent">{{ due(task).text }}</span> @if (whose(task); as text) { · {{ text }} } }
              @if ((snooze() || about()) && task.companyId && task.companyName) { · <a class="who" [routerLink]="['/companies', task.companyId]">{{ task.companyName }}</a> }
              @if ((snooze() || about()) && task.dealId) { · <a class="who" [routerLink]="['/deals', task.dealId]">Deal</a> }
              @if (task.personId && task.personName && task.personId !== hidePerson()) { · <a class="who" [routerLink]="['/people', task.personId]">{{ task.personName }}</a> }
            </p>
          </div>
          <div class="bd-actions">
            @if (task.isCompleted) {
              <button type="button" class="bd-btn" [disabled]="busy()" (click)="reopen(task)" [attr.aria-label]="'Reopen: ' + task.title">Reopen</button>
            } @else {
              @if (snooze()) {
                <bd-menu [label]="'Snooze: ' + task.title" text="Snooze">
                  <button type="button" class="bd-btn" (click)="postpone(task, 1)">Tomorrow</button>
                  <button type="button" class="bd-btn" (click)="postpone(task, 3)">In 3 days</button>
                  <button type="button" class="bd-btn" (click)="postpone(task, 7)">Next week</button>
                </bd-menu>
              }
              <button type="button" class="bd-btn" [class.bd-btn--main]="snooze()" [disabled]="busy()" (click)="complete(task)" [attr.aria-label]="'Done: ' + task.title">Done</button>
            }
            @if (!snooze() && (!task.isCompleted || canDelete(task))) {
              <bd-menu [label]="'More for: ' + task.title" icon="more">
                @if (!task.isCompleted) { <button type="button" class="bd-btn" (click)="edit(task)">{{ account.isTeam() ? 'Change name, date or who does it' : 'Change name or date' }}</button> }
                @if (canDelete(task)) { <button type="button" class="bd-btn" (click)="remove(task)">Delete</button> }
              </bd-menu>
            }
          </div>
        </li>
      }
    </ul>

    @if (editing(); as task) {
      <bd-modal #window heading="Change task" help="change-task" (closed)="editing.set(null)">
        <form class="bd-stack" (ngSubmit)="saveEdit(task)" novalidate>
          <label class="bd-field"><span>What to do <span class="bd-req">(required)</span></span><input class="bd-input" name="title" [(ngModel)]="title" [attr.aria-invalid]="!!error()" /></label>
          <label class="bd-field"><span>When</span><input class="bd-input" type="date" name="dueOn" [(ngModel)]="dueOn" /></label>
          <bd-who-does [(value)]="assigned" />
          @if (error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
          <div class="bd-actions bd-actions--end bd-dialog__foot">
            <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
            <button type="submit" class="bd-btn bd-btn--main" [disabled]="busy()">Save</button>
          </div>
        </form>
      </bd-modal>
    }
  `,
  styles: `
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2) var(--space-3); padding: var(--space-3) 0; }
    .what { flex: 1 1 180px; min-width: 0; }
    .title { font-weight: 600; }
    .done .title { text-decoration: line-through; color: var(--muted); }
    .who { display: inline-block; padding: 12px 0; margin: -12px 0; }
  `,
})
export class TaskList {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);

  readonly tasks = input.required<TaskItem[]>();
  readonly snooze = input(false);
  /** Links to who it is about, where the page doesn't say it. */
  readonly about = input(false);
  /** On this person's own page, their name says nothing. */
  readonly hidePerson = input<string | null>(null);

  protected readonly busy = signal(false);
  protected readonly editing = signal<TaskItem | null>(null);
  protected readonly title = signal('');
  protected readonly dueOn = signal<string | null>('');
  protected readonly assigned = signal('');
  protected readonly error = signal('');
  /** A member deletes only what they wrote themselves. A task somebody gave them can be done, not deleted. */
  protected canDelete = (task: TaskItem): boolean => this.account.isManager() || task.createdByUserId === this.account.me()?.userId;
  /** "Done", and in a team who does it or did it. */
  protected whose = (task: TaskItem): string =>
    whoDoes(task, { does: this.account.nameOf(task.assignedToUserId), gave: this.account.nameOf(task.createdByUserId), did: this.account.nameOf(task.completedByUserId) });
  private readonly today = computed(() => this.account.today());

  protected due = (task: TaskItem) => dueLabel(task.dueOn, this.today());

  protected complete(task: TaskItem): Promise<void> {
    return this.act(async () => {
      await this.api.completeTask(task.id);
      this.toasts.show('Done.', { label: 'Undo', run: () => void this.reopen(task) });
    });
  }

  protected reopen(task: TaskItem): Promise<void> {
    return this.act(() => this.api.reopenTask(task.id));
  }

  protected postpone(task: TaskItem, days: number): Promise<void> {
    return this.act(async () => {
      const dueOn = addDays(this.today(), days);
      await this.api.rescheduleTask(task.id, dueOn);
      this.toasts.show(`Moved to ${dueLabel(dueOn, this.today()).text}.`, {
        label: 'Undo',
        run: () => void this.act(() => this.api.rescheduleTask(task.id, task.dueOn)),
      });
    });
  }

  protected async remove(task: TaskItem): Promise<void> {
    if (await this.confirm.ask({ title: 'Delete this task?', text: task.title, yes: 'Delete' })) {
      await this.act(() => this.api.deleteTask(task.id));
    }
  }

  protected edit(task: TaskItem): void {
    this.title.set(task.title);
    this.dueOn.set(task.dueOn ?? '');
    this.assigned.set(task.assignedToUserId ?? '');
    this.error.set('');
    this.editing.set(task);
  }

  protected async saveEdit(task: TaskItem): Promise<void> {
    if (!this.title().trim()) return this.error.set('Write what there is to do.');
    this.busy.set(true);
    try {
      if (this.title().trim() !== task.title) await this.api.renameTask(task.id, this.title());
      if ((this.dueOn() || null) !== task.dueOn) await this.api.rescheduleTask(task.id, this.dueOn() || null);
      if (this.account.isTeam() && this.assigned() && this.assigned() !== task.assignedToUserId) await this.api.assignTask(task.id, this.assigned());
      this.editing.set(null);
    } catch (error) {
      const problem = toProblem(error);
      this.error.set(problem.fields['title'] ?? problem.message);
    } finally {
      this.busy.set(false);
    }
  }

  private async act(action: () => Promise<unknown>): Promise<void> {
    this.busy.set(true);
    try {
      await action();
    } catch (error) {
      this.toasts.failed(error);
    } finally {
      this.busy.set(false);
    }
  }
}
