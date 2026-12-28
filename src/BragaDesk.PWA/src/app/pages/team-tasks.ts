import { Component, computed, inject, input, linkedSignal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { live } from '../core/live';
import { Pager, ProblemCard, Skeletons } from '../shared/bits';
import { PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';
import { TaskList } from '../shared/task-list';

const PAGE_SIZE = 25;

/** /team/:id/tasks: what somebody on the team has to do, the oldest date first. */
@Component({
  selector: 'bd-team-tasks',
  imports: [Icon, PageTitle, Pager, ProblemCard, RouterLink, Skeletons, TaskList],
  template: `
    <div class="bd-stack">
      <p><a class="bd-btn bd-btn--quiet back" routerLink="/team"><bd-icon name="left" [size]="18" /> Team</a></p>
      <bd-title help="team-tasks">{{ title() }}</bd-title>
      @if (!name()) { <div class="bd-card"><p>This person is not on your team.</p></div> }
      @else if (list.problem(); as problem) { <bd-problem [problem]="problem" (retry)="list.reload()" /> }
      @else if (list.data(); as tasks) {
        <section class="bd-card" aria-label="Open tasks">
          @if (tasks.items.length) { <bd-task-list [tasks]="tasks.items" [about]="true" /> }
          @else { <p>No open tasks. A task shows up here when somebody writes it and chooses {{ name() === 'You' ? 'you' : name() }} under “Who does it”.</p> }
        </section>
        <bd-pager [page]="page()" [size]="tasks.pageSize" [total]="tasks.totalCount" (go)="page.set($event)" />
      } @else { <bd-skeletons [count]="3" /> }
    </div>
  `,
  styles: `
    .bd-stack { max-width: 860px; }
    .back { margin-left: calc(-1 * var(--space-3)); }
  `,
})
export class TeamTasksPage {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  readonly id = input.required<string>();
  protected readonly page = linkedSignal({ source: this.id, computation: () => 1 });
  /** Also when alone: then the only one is "You". */
  protected readonly name = computed(() => this.account.team().find((t) => t.id === this.id())?.name ?? null);
  protected readonly title = computed(() => (this.name() === 'You' ? 'Your open tasks' : this.name() ? `Open tasks of ${this.name()}` : 'Open tasks'));
  protected readonly list = live(
    () => `team-tasks ${this.id()} ${this.page()}`,
    () => this.api.tasks({ assignedTo: this.id(), done: false, page: this.page(), pageSize: PAGE_SIZE }),
  );
}
