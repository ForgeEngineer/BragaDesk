import { Component, computed, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { dayHeading, todayIn } from '../core/dates';
import { live } from '../core/live';
import { ACTIVITY_LABELS, Activity } from '../core/models';
import { ActivityFilters, activityApiQuery, activityUrlParams, readActivityFilters, validDay } from '../core/url-filters';
import { urlFilters } from '../core/use-url-filters';
import { ActivityItem } from '../shared/activity-item';
import { Pager, ProblemCard, Skeletons } from '../shared/bits';
import { CaptureService } from '../core/capture.service';
import { CheckLine } from '../shared/check-line';
import { PageTitle } from '../shared/help';
import { ReplyNewsCard } from '../shared/reply-panel';

const PAGE_SIZE = 25;

/** Everything that was logged, newest first, under the day it happened. */
@Component({
  selector: 'bd-activity-page',
  imports: [ActivityItem, CheckLine, FormsModule, PageTitle, Pager, ProblemCard, ReplyNewsCard, Skeletons],
  template: `
    <div class="bd-stack">
      <div><bd-title help="activity">Activity</bd-title><bd-check-line /></div>
      <bd-reply-news />
      <div class="tools">
        <label class="bd-field"><span>What</span>
          <select class="bd-input" name="type" [ngModel]="f().type" (ngModelChange)="url.go({ type: $event })">
            <option [ngValue]="null">Everything</option>
            @for (t of types; track t.value) { <option [ngValue]="t.value">{{ t.label }}</option> }
          </select></label>
        @if (account.isTeam()) {
          <label class="bd-field"><span>Who</span>
            <select class="bd-input" name="by" [ngModel]="f().by ?? ''" (ngModelChange)="url.go({ by: $event || undefined })">
              <option value="">Everybody</option>
              @for (t of account.team(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }
            </select></label>
        }
        <label class="bd-field"><span>Who contacted whom</span>
          <select class="bd-input" name="direction" [ngModel]="f().direction" (ngModelChange)="url.go({ direction: $event })">
            <option [ngValue]="null">Either way</option><option [ngValue]="1">{{ account.isTeam() ? 'We contacted them' : 'I contacted them' }}</option><option [ngValue]="2">{{ account.isTeam() ? 'They contacted us' : 'They contacted me' }}</option>
          </select></label>
        <label class="bd-field"><span>From</span><input #from class="bd-input" type="date" name="from" [value]="f().from ?? ''" (change)="day('from', from.value)" /></label>
        <label class="bd-field"><span>To</span><input #to class="bd-input" type="date" name="to" [value]="f().to ?? ''" (change)="day('to', to.value)" /></label>
        <label class="bd-check"><input type="checkbox" name="imported" [ngModel]="f().imported" (ngModelChange)="url.go({ imported: $event })" /> Show import notes</label>
      </div>

      @if (list.problem(); as problem) { <bd-problem [problem]="problem" (retry)="list.reload()" /> }
      @else if (list.data(); as page) {
        @for (d of days(); track d.day) {
          <section class="bd-card" [attr.aria-label]="d.heading">
            <h2>{{ d.heading }}</h2>
            <ul class="bd-divided">@for (a of d.items; track a.id) { <li bd-activity [activity]="a" [links]="true" [timeOnly]="true"></li> }</ul>
          </section>
        } @empty {
          <div class="bd-card empty">
            @if (filtered()) { <p>Nothing matches.</p><button type="button" class="bd-btn" (click)="clear()">Clear the filters</button> }
            @else { <p>Nothing here yet. Every call, email, meeting and note you write down shows up here, newest first.</p><button type="button" class="bd-btn bd-btn--main" (click)="capture.open()">Write what happened</button> }
          </div>
        }
        <bd-pager [page]="f().page" [size]="page.pageSize" [total]="page.totalCount" (go)="turnTo($event)" />
      } @else { <bd-skeletons [count]="5" /> }
    </div>
  `,
  styles: `
    .tools { display: flex; flex-wrap: wrap; align-items: end; gap: var(--space-3); }
    .tools .bd-field { flex: 0 1 200px; }
    .empty { display: grid; gap: var(--space-3); justify-items: start; }
    @media (max-width: 599px) { .tools .bd-field { flex: 1 1 140px; } }
  `,
})
export class ActivityPage {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  protected readonly capture = inject(CaptureService);

  protected readonly types = Object.entries(ACTIVITY_LABELS).map(([value, label]) => ({ value: Number(value), label }));
  protected readonly url = urlFilters<ActivityFilters>(readActivityFilters, activityUrlParams);
  protected readonly f = this.url.filters;
  protected readonly filtered = computed(() => !!(this.f().type || this.f().direction || this.f().from || this.f().to || this.f().by));
  protected readonly list = live(
    () => `activity ${JSON.stringify(this.f())}`,
    () => this.api.activities({ ...activityApiQuery(this.f()), page: this.f().page, pageSize: PAGE_SIZE }),
  );

  protected readonly days = computed(() => {
    const days: { day: string; heading: string; items: Activity[] }[] = [];
    for (const a of this.list.data()?.items ?? []) {
      const day = todayIn(this.account.timeZone(), new Date(a.occurredUtc));
      if (days.at(-1)?.day !== day) days.push({ day, heading: dayHeading(day, this.account.today()), items: [] });
      days.at(-1)!.items.push(a);
    }
    return days;
  });

  protected day(which: 'from' | 'to', value: string): void {
    if (value === '' || validDay(value)) this.url.go({ [which]: value || null });
  }

  protected clear(): void {
    this.url.go({ type: null, direction: null, from: null, to: null, by: undefined });
  }

  protected turnTo(page: number): void {
    this.url.go({ page });
    window.scrollTo({ top: 0 });
  }
}
