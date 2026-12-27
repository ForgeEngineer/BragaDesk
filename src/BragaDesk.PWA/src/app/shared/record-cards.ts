import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api, Query, RecordKind } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { expiryLabel } from '../core/dates';
import { live } from '../core/live';
import { Activity, ActivityType, DEAL_STAGES, Paged, STATUSES, labelOf } from '../core/models';
import { formatMoney } from '../core/money';
import { toProblem } from '../core/problem';
import { ToastService } from '../core/toast.service';
import { ActivityItem } from './activity-item';
import { Pager, ProblemCard } from './bits';
import { DealForm } from './deal-forms';
import { Hint } from './help';
import { Icon } from './icon';
import { Picked } from './record-picker';
import { TaskList } from './task-list';
import { WhoDoes } from './team';

/** Status, tags and Do not contact: the three things that save as soon as they are changed. */
@Component({
  selector: 'bd-record-labels',
  imports: [FormsModule, Hint, Icon],
  template: `
    @if (doNotContact()) {
      <p class="banner"><bd-icon name="ban" /> <span>Do not contact. {{ reason() }}</span></p>
    }
    <div class="row">
      @if (statusFrom(); as company) {
        <span>Status: <strong>{{ statusLabel() }}</strong>&ngsp;<span class="bd-muted">(from {{ company }})</span></span>
      } @else {
        <span class="bd-with-hint"><label class="status"><span>Status</span>
          <select class="bd-input" name="status" [ngModel]="status()" (ngModelChange)="setStatus($event)">
            @for (s of statuses; track s.value) { <option [ngValue]="s.value">{{ s.label }}</option> }
          </select>
        </label><bd-hint about="status" /></span>
      }
      @if (account.isTeam()) {
        @if (statusFrom(); as company) {
          <span>In charge: <strong>{{ inChargeName() }}</strong>&ngsp;<span class="bd-muted">(from {{ company }})</span></span>
        } @else {
          <span class="bd-with-hint"><label class="status"><span>In charge</span>
            <select class="bd-input" name="inCharge" [ngModel]="inCharge() ?? ''" (ngModelChange)="putInCharge($event)">
              <option value="">Nobody</option>
              @for (t of account.team(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }
            </select>
          </label><bd-hint about="in-charge" /></span>
        }
      }
      <span class="bd-with-hint"><label class="bd-check"><input type="checkbox" [checked]="ownDoNotContact()" (click)="toggleDoNotContact($event)" /> Do not contact</label><bd-hint about="do-not-contact" /></span>
    </div>
    <div class="row tags">
      @for (tag of tags(); track tag) {
        <span class="bd-chip tag">{{ tag }}<button type="button" (click)="save(without(tag))" [attr.aria-label]="'Remove tag ' + tag"><bd-icon name="close" [size]="16" /></button></span>
      }
      <form (ngSubmit)="add()"><input class="bd-input" name="tag" aria-label="Add a tag" placeholder="Add a tag" autocomplete="off" [attr.list]="'tags-' + kind()" [(ngModel)]="newTag" (focus)="loadKnown()" />
        <datalist [id]="'tags-' + kind()">@for (t of known(); track t) { <option [value]="t"></option> }</datalist>
        @if (newTag().trim()) { <button type="submit" class="bd-btn">Add</button> }
      </form><bd-hint about="tags" />
    </div>
  `,
  styles: `
    :host { display: grid; gap: var(--space-3); }
    .row { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2) var(--space-4); }
    .tags { gap: var(--space-2); }
    .status { display: inline-flex; align-items: center; gap: var(--space-2); font-weight: 600; }
    .status select { width: auto; }
    .tag { padding: 0 0 0 14px; min-height: var(--tap); gap: 0; }
    .tag button { width: var(--tap); height: var(--tap); display: grid; place-items: center; border: 0; background: none; border-radius: var(--radius-pill); }
    form { display: flex; gap: var(--space-2); }
    form input { width: 150px; }
    .banner { display: flex; align-items: center; gap: var(--space-2); padding: var(--space-3); border-radius: var(--radius-control); background: var(--urgent-soft); color: var(--urgent); font-weight: 600; }
  `,
})
export class RecordLabels {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);

  readonly kind = input.required<RecordKind>();
  readonly id = input.required<string>();
  readonly name = input.required<string>();
  readonly status = input.required<number>();
  /** The company a person's status comes from; it can't be changed here then. */
  readonly statusFrom = input<string | null>(null);
  readonly inCharge = input.required<string | null | undefined>();
  protected readonly inChargeName = computed(() => this.account.nameOf(this.inCharge()) ?? 'Nobody');
  readonly tags = input.required<string[]>();
  readonly doNotContact = input.required<boolean>();
  readonly ownDoNotContact = input.required<boolean>();

  protected readonly statuses = STATUSES;
  protected readonly newTag = signal('');
  protected readonly known = signal<string[]>([]);
  protected readonly statusLabel = computed(() => labelOf(STATUSES, this.status()));
  protected readonly reason = computed(() =>
    this.ownDoNotContact() ? 'Call, Email and LinkedIn are turned off.' : `${this.statusFrom()} is marked Do not contact, so Call, Email and LinkedIn are turned off.`,
  );

  protected without = (tag: string): string[] => this.tags().filter((t) => t !== tag);

  protected setStatus(status: number): Promise<boolean> {
    return this.act(() => this.api.setStatus(this.kind(), this.id(), status));
  }

  protected putInCharge(userId: string): Promise<boolean> {
    return this.act(() => this.api.setInCharge(this.kind(), this.id(), userId || null));
  }
  protected async toggleDoNotContact(event: Event): Promise<void> {
    event.preventDefault(); // the box follows the saved value
    const turnOn = !this.ownDoNotContact();
    const sure = !turnOn || (await this.confirm.ask({
      title: `Stop contacting ${this.name()}?`,
      text: 'The contact buttons are turned off and nobody is reminded to follow up. You can undo this at any time.',
      yes: 'Do not contact',
    }));
    if (sure) await this.act(() => this.api.setDoNotContact(this.kind(), this.id(), turnOn));
  }

  protected async loadKnown(): Promise<void> {
    if (this.known().length) return;
    try {
      this.known.set((await (this.kind() === 'companies' ? this.api.companyTags() : this.api.peopleTags())).map((t) => t.tag));
    } catch {
      /* only suggestions */
    }
  }

  protected async add(): Promise<void> {
    const tag = this.newTag().trim();
    if (tag && (await this.save([...this.tags(), tag]))) this.newTag.set('');
  }

  protected save(tags: string[]): Promise<boolean> {
    return this.act(() => this.api.setTags(this.kind(), this.id(), tags));
  }

  private async act(action: () => Promise<unknown>): Promise<boolean> {
    try {
      await action();
      return true;
    } catch (error) {
      const problem = toProblem(error);
      const field = Object.values(problem.fields)[0];
      if (field) await this.confirm.tell('That was not saved', field);
      else this.toasts.failed(error);
      return false;
    }
  }
}

/** Open tasks of a company, person or deal, the last ones done, and a line to add one. */
@Component({
  selector: 'bd-tasks-card',
  imports: [FormsModule, Hint, ProblemCard, TaskList, WhoDoes],
  template: `
    <section class="bd-card" aria-label="Tasks">
      <div class="bd-card__head"><span class="bd-with-hint"><h2>To do</h2><bd-hint about="next-step" /></span></div>
      @if (open.data(); as page) {
        @if (page.items.length) { <bd-task-list [tasks]="page.items" [hidePerson]="personId()" /> }
        @else { <p class="bd-muted">Nothing to do yet. Write your next step here: what you will do, and on which day.</p> }
        @if (page.totalCount > page.items.length) { <p class="bd-muted bd-small">Showing the first {{ page.items.length }} of {{ page.totalCount }}.</p> }
      } @else if (open.problem(); as problem) { <bd-problem [problem]="problem" (retry)="open.reload()" /> }

      <form class="add" (ngSubmit)="add()" novalidate>
        <input class="bd-input" name="title" aria-label="New task" placeholder="Add something to do" autocomplete="off" [(ngModel)]="title" />
        @if (title().trim()) {
          <input class="bd-input date" type="date" name="dueOn" aria-label="When" [(ngModel)]="dueOn" />
          @if (account.isTeam()) { <bd-who-does class="whose" [(value)]="whose" /> }
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="saving()">Add</button>
        }
      </form>
      @if (error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }

      @if (done.data()?.items?.length) {
        <details><summary>Done ({{ done.data()!.totalCount }})</summary><bd-task-list [tasks]="done.data()!.items" [hidePerson]="personId()" /></details>
      }
    </section>
  `,
  styles: `
    .add { display: flex; flex-wrap: wrap; gap: var(--space-2); margin-top: var(--space-2); }
    .add > :first-child { flex: 1 1 200px; }
    .date { width: auto; flex: 1 1 150px; }
    .whose { flex: 1 1 100%; }
    details { margin-top: var(--space-2); }
    summary { min-height: var(--tap); display: flex; align-items: center; color: var(--accent); font-weight: 600; cursor: pointer; }
  `,
})
export class TasksCard {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  protected readonly whose = signal(this.account.me()?.userId ?? '');
  readonly companyId = input<string | null>(null);
  readonly personId = input<string | null>(null);
  readonly dealId = input<string | null>(null);

  /** What a new task is linked to. */
  private readonly link = computed((): Record<string, string> =>
    this.dealId() ? { dealId: this.dealId()! } : this.companyId() ? { companyId: this.companyId()! } : { personId: this.personId()! },
  );
  private readonly query = computed((): Query => (this.companyId() ? { ...this.link(), related: true } : this.link()));
  private readonly key = () => JSON.stringify(this.query());
  protected readonly open = live(() => `tasks-open ${this.key()}`, () => this.api.tasks({ ...this.query(), done: false, pageSize: 50 }), { fresh: true });
  protected readonly done = live(() => `tasks-done ${this.key()}`, () => this.api.tasks({ ...this.query(), done: true, sortBy: 'createdUtc', sortDescending: true, pageSize: 10 }), { fresh: true });

  protected readonly title = signal('');
  protected readonly dueOn = signal('');
  protected readonly saving = signal(false);
  protected readonly error = signal('');

  protected async add(): Promise<void> {
    if (!this.title().trim() || this.saving()) return;
    this.saving.set(true);
    this.error.set('');
    try {
      await this.api.createTask({ title: this.title(), dueOn: this.dueOn() || null, ...this.link(), ...(this.account.isTeam() ? { assignedToUserId: this.whose() } : {}) });
      this.title.set('');
      this.whose.set(this.account.me()?.userId ?? '');
      this.dueOn.set('');
    } catch (error) {
      const problem = toProblem(error);
      this.error.set(problem.fields['title'] ?? problem.message);
    } finally {
      this.saving.set(false);
    }
  }
}

/** Paged activities: the whole timeline, or only the notes. */
@Component({
  selector: 'bd-history-card',
  imports: [ActivityItem, Pager, ProblemCard],
  template: `
    @if (!notesOnly() || page.data()?.totalCount) {
      <section class="bd-card" [attr.aria-label]="notesOnly() ? 'Notes' : 'Timeline'">
        <div class="bd-card__head"><h2>{{ notesOnly() ? 'Notes' : 'Timeline' }}</h2></div>
        @if (page.data(); as result) {
          <ul class="bd-divided">
            @for (a of result.items; track a.id) { <li bd-activity [activity]="a" [notesOnly]="notesOnly()" [showPerson]="!personId()"></li> }
            @empty { <li class="bd-muted">Nothing has happened yet. Use “What happened?” after you talk to them.</li> }
          </ul>
          <bd-pager [page]="number()" [size]="result.pageSize" [total]="result.totalCount" (go)="number.set($event)" />
        } @else if (page.problem(); as problem) { <bd-problem [problem]="problem" (retry)="page.reload()" /> }
      </section>
    }
  `,
  styles: `:host:empty { display: none; } /* no notes: no gap either */`,
})
export class HistoryCard {
  private readonly api = inject(Api);

  readonly companyId = input<string | null>(null);
  readonly personId = input<string | null>(null);
  readonly dealId = input<string | null>(null);
  readonly notesOnly = input(false);

  protected readonly number = signal(1);
  protected readonly page = live(
    () => `history ${this.companyId()} ${this.personId()} ${this.dealId()} ${this.notesOnly()} ${this.number()}`,
    () => this.load(),
    { fresh: true },
  );

  private load(): Promise<Paged<Activity>> {
    const paging = { page: this.number(), pageSize: this.notesOnly() ? 5 : 10 };
    const type: Query = this.notesOnly() ? { type: ActivityType.Note } : {};
    if (this.dealId()) return this.api.activities({ ...paging, ...type, dealId: this.dealId()! });
    if (this.personId()) return this.api.activities({ ...paging, ...type, personId: this.personId()! });
    return this.notesOnly()
      ? this.api.activities({ ...paging, ...type, companyId: this.companyId()! })
      : this.api.companyTimeline(this.companyId()!, paging);
  }
}

/** The deals of a company or a person, and a button to start one with them. */
@Component({
  selector: 'bd-deals-card',
  imports: [DealForm, Icon, RouterLink],
  template: `
    @if (deals.data()?.items; as items) {
      <section class="bd-card" aria-label="Deals">
        <div class="bd-card__head"><h2>Deals</h2><button type="button" class="bd-btn" (click)="adding.set(true)"><bd-icon name="plus" [size]="18" /> New deal</button></div>
        <ul class="bd-divided">
          @for (d of items; track d.id) {
            <li><a class="title bd-break" [routerLink]="['/deals', d.id]">{{ d.title }}</a>
              <p class="bd-small bd-muted">{{ stage(d.stage) }}@if (d.value !== null) { · {{ money(d.value) }} }@if (d.isOpen && d.expiresOn) { · <span [class.bd-urgent]="expiry(d.expiresOn).urgent">{{ expiry(d.expiresOn).text }}</span> }</p>
              @if (d.isOpen && !d.nextStep) { <p class="bd-small bd-urgent">No next step</p> }</li>
          } @empty { <li class="bd-muted">No deals yet. A deal is a job or a sale you hope to win.</li> }
        </ul>
      </section>
      @if (adding()) { <bd-deal-form [startCompany]="company()" [startPerson]="person()" (closed)="adding.set(false)" /> }
    }
  `,
  styles: `li { padding: var(--space-3) 0; } .title { display: inline-flex; align-items: center; min-height: var(--tap); margin: -10px 0 -6px; font-weight: 600; color: var(--text); }`,
})
export class DealsCard {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  /** On a person's page: the person, and their company so a new deal starts with both. */
  readonly company = input<Picked | null>(null);
  readonly person = input<Picked | null>(null);

  protected readonly adding = signal(false);
  protected readonly deals = live(
    () => `deals ${this.company()?.id} ${this.person()?.id}`,
    () => this.api.deals({ pageSize: 100, ...(this.person() ? { personId: this.person()!.id } : { companyId: this.company()!.id }) }),
    { fresh: true },
  );
  protected stage = (value: number): string => labelOf(DEAL_STAGES, value);
  protected money = formatMoney;
  protected expiry = (value: string) => expiryLabel(value, this.account.today());
}
