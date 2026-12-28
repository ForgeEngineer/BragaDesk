import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { ago } from '../core/dates';
import { ROLE_LABELS, TeamMemberWork, TeamThing, TeamWork } from '../core/models';
import { whoDid } from '../core/team';
import { Hint } from './help';

const count = (n: number, one: string): string => `${n} ${one}${n === 1 ? '' : 's'}`;

/**
 * What everybody did in the last days and has to do, and the latest things. The order is the server's: the user, then by
 * name. Nothing here compares people, and nothing says when somebody was last here.
 */
@Component({
  selector: 'bd-team-work',
  imports: [Hint, RouterLink],
  template: `
    <section class="part" aria-labelledby="t-work">
      <div><div class="bd-label"><h2 id="t-work">{{ alone() ? 'What you are doing' : 'What the team is doing' }}</h2><bd-hint about="team-work" /></div>
        <p class="bd-muted">The numbers are for the last {{ work().days }} days, today included.</p></div>
      <ul class="cards" [class.one]="alone()">
        @for (p of work().people; track p.id) {
          <li class="bd-card">
            <div class="name"><h3 class="bd-break">{{ p.name }}@if (isMe(p)) {&ngsp;<span class="bd-muted">(you)</span>}</h3><span class="bd-chip bd-chip--plain">{{ roles[p.role] }}</span></div>
            <dl>@for (n of numbers(p); track n.label) { <div><dd>{{ n.count }}</dd><dt>{{ n.label }}</dt></div> }</dl>
            <p class="bd-break last">
              @if (p.last; as a) { Last: @if (link(a); as to) { <a [routerLink]="to">{{ did(a, isMe(p) ? 'You' : p.name) }}</a> } @else { {{ did(a, isMe(p) ? 'You' : p.name) }} }, {{ when(a) }} }
              @else { Nothing written down yet. }
            </p>
            <p>{{ p.customers ? 'In charge of ' + customers(p) : 'In charge of no customers' }}</p>
            <div class="bd-actions">
              @if (p.openTasks) { <a class="bd-btn" [routerLink]="['/team', p.id, 'tasks']" [attr.aria-label]="tasks(p) + ': ' + p.name">{{ tasks(p) }}</a> }
              @else { <p class="none">No open tasks</p> }
              <a class="bd-btn" routerLink="/activity" [queryParams]="alone() ? {} : { by: p.id }" [attr.aria-label]="'See everything: ' + p.name">See everything</a>
            </div>
          </li>
        }
      </ul>
    </section>

    @if (!alone()) {
      <section class="bd-card" aria-labelledby="t-latest"><h2 id="t-latest">Latest from the team</h2>
        <ul class="bd-divided latest">
          @for (a of work().latest; track a.id) {
            <li class="bd-break">@if (link(a); as to) { <a [routerLink]="to">{{ did(a, account.nameOf(a.byUserId)) }}</a> } @else { {{ did(a, account.nameOf(a.byUserId)) }} }, {{ when(a) }}</li>
          } @empty { <li>Nothing yet. When somebody here writes down a call, an email, a meeting or a note, you see it here.</li> }
        </ul></section>
    }
  `,
  styles: `
    :host, .part { display: grid; gap: var(--space-4); min-width: 0; }
    .part { gap: var(--space-3); }
    ul { list-style: none; padding: 0; margin: 0; }
    .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 340px), 1fr)); gap: var(--space-3); }
    .cards.one { grid-template-columns: minmax(0, 560px); }
    .cards li { display: grid; gap: var(--space-2); align-content: start; min-width: 0; }
    .cards .bd-actions { align-self: end; }
    .name { display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); }
    h3 { min-width: 0; }
    dl { display: flex; flex-wrap: wrap; gap: var(--space-2) var(--space-5); margin: 0; }
    dl div { display: grid; }
    dd { margin: 0; font-size: 22px; font-weight: 700; line-height: 1.2; }
    dt { color: var(--muted); font-size: 14px; }
    .none { display: inline-flex; align-items: center; min-height: var(--tap); color: var(--muted); }
    /* Inline, so that the time goes on right behind the name on a phone; the padding makes it big enough to touch. */
    .last a, .latest a { padding: 13px 0; font-weight: 600; }
    .latest li { padding: var(--space-3) 0; }
  `,
})
export class TeamWorkView {
  protected readonly account = inject(AccountService);
  readonly work = input.required<TeamWork>();
  protected readonly alone = computed(() => this.work().people.length === 1);
  protected readonly roles = ROLE_LABELS;
  private readonly now = signal(Date.now());

  constructor() {
    const tick = setInterval(() => this.now.set(Date.now()), 30_000);
    inject(DestroyRef).onDestroy(() => clearInterval(tick));
  }

  protected isMe = (p: TeamMemberWork): boolean => p.id === this.account.me()?.userId;

  protected numbers = (p: TeamMemberWork): { label: string; count: number }[] => [
    { label: 'Calls', count: p.calls },
    { label: 'Emails', count: p.emails },
    { label: 'Meetings', count: p.meetings },
    { label: 'Notes', count: p.notes },
    ...(p.linkedInMessages ? [{ label: 'LinkedIn', count: p.linkedInMessages }] : []),
  ];

  protected customers = (p: TeamMemberWork): string => count(p.customers, 'customer');
  protected tasks = (p: TeamMemberWork): string => count(p.openTasks, 'open task') + (p.overdueTasks ? `, ${p.overdueTasks} overdue` : '');

  /** "Ana called Moonrise Bakery". */
  protected did = (a: TeamThing, by: string | null): string => whoDid({ ...a, isImported: false }, by, a.with);
  protected link = (a: TeamThing): string[] | null => (a.companyId ? ['/companies', a.companyId] : a.personId ? ['/people', a.personId] : null);
  /** In the middle of a sentence: "yesterday, 9:00 AM". */
  protected when = (a: TeamThing): string =>
    ago(a.occurredUtc, this.now(), this.account.timeZone(), this.account.today()).replace(/^(Today|Yesterday)/, (day) => day.toLowerCase());
}
