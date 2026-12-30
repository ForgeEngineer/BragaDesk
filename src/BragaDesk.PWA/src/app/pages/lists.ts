import { Component, Signal, computed, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { companyContact, personContact } from '../core/links';
import { distanceText } from '../core/distance';
import { live } from '../core/live';
import { LogService } from '../core/log.service';
import { MessageService } from '../core/message.service';
import { Company, CompanyViewCounts, Person, STATUSES, labelOf } from '../core/models';
import {
  CompanyFilters, CompanySort, CompanyView, PeopleFilters, PeopleSort, companyApiQuery, companyApiSort, companySort, companyUrlParams, peopleApiQuery,
  peopleUrlParams, readCompanyFilters, readPeopleFilters,
} from '../core/url-filters';
import { urlFilters } from '../core/use-url-filters';
import { NextStepText, Pager, ProblemCard, Skeletons } from '../shared/bits';
import { ContactActions, Contacted } from '../shared/contact-actions';
import { CompanyForm, PersonForm } from '../shared/forms';
import { Hint, PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';
import { WordKey } from '../help/keys';
import { NearestNote } from '../shared/nearest';
import { TagChips, TagFilter } from '../shared/tag-filter';
import { InCharge, InChargeFilterSelect } from '../shared/team';

const PAGE_SIZE = 25;

const VIEWS: { view: CompanyView | null; label: string; count: keyof CompanyViewCounts; hint?: WordKey }[] = [
  { view: null, label: 'All', count: 'all' },
  { view: 'neverContacted', label: 'Never contacted', count: 'neverContacted' },
  { view: 'waitingOnReply', label: 'Waiting on reply', count: 'waitingOnReply', hint: 'waiting' },
  { view: 'activeDeal', label: 'Active deal', count: 'activeDeal', hint: 'active-deal' },
  { view: 'customers', label: 'Customers', count: 'customers' },
];

const SORTS: { sort: CompanySort; label: string }[] = [
  { sort: 'best', label: 'Best to contact first' },
  { sort: 'nearest', label: 'Nearest first' },
  { sort: 'name', label: 'Name' },
  { sort: 'updated', label: 'Recently updated' },
];

/** Keep in sync with what the two lists share: same rows, same toolbar. */
const LIST_STYLES = `
  .top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-3); }
  .tools { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2) var(--space-3); }
  .search { position: relative; flex: 1 1 260px; }
  .search bd-icon { position: absolute; left: 12px; top: 12px; color: var(--muted); }
  .search input { padding-left: 40px; }
  .tools select { width: auto; max-width: 100%; flex: 0 1 240px; }
  .bar { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2) var(--space-4); min-width: 0; }
  .views { min-width: 0; }
  .imported { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2) var(--space-3); }
  .views .count { font-size: 14px; }
  .order { display: inline-flex; align-items: center; justify-self: start; gap: var(--space-2); font-weight: 600; font-size: 14px; }
  .order select { width: auto; }
  ul:empty { display: none; }
  ul.stale { opacity: 0.55; }
  li.bd-card { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-3); justify-content: space-between; }
  .what { flex: 1 1 320px; min-width: 0; display: grid; gap: 2px; }
  .name { display: flex; flex-wrap: wrap; align-items: center; gap: 0 var(--space-2); }
  .name > a { display: inline-flex; align-items: center; min-height: var(--tap); margin: -6px 0; color: var(--text); font-weight: 700; font-size: 17px; text-decoration: none; overflow-wrap: anywhere; }
  .name > a:hover { text-decoration: underline; }
  .link { display: inline-block; padding: 11px 0; margin: -11px 0; }
  .row-actions { flex: 0 1 auto; }
  .empty { display: grid; gap: var(--space-3); justify-items: start; }
  @media (max-width: 599px) {
    .tools select { flex: 1 1 130px; }
    .what { flex-basis: 100%; }
    .row-actions { width: 100%; flex-wrap: nowrap; }
    .row-actions .happened { flex: 1; }
  }
`;

@Component({
  selector: 'bd-companies',
  imports: [CompanyForm, ContactActions, FormsModule, Hint, Icon, InCharge, InChargeFilterSelect, NearestNote, NextStepText, PageTitle, Pager, PersonForm, ProblemCard, RouterLink, Skeletons, TagChips, TagFilter],
  template: `
    <div class="bd-stack">
      <div class="top"><bd-title help="companies">Companies</bd-title><div class="bd-actions">@if (account.isManager()) { <a class="bd-btn" routerLink="/companies/import">Import</a> }<button type="button" class="bd-btn bd-btn--main" (click)="adding.set(true)"><bd-icon name="plus" /> New company</button></div></div>

      <div class="tools">
        <div class="search"><bd-icon name="search" /><input class="bd-input" type="search" name="q" aria-label="Search companies" placeholder="Search by name, website or city" autocomplete="off" [ngModel]="url.typed()" (ngModelChange)="url.type($event)" /></div>
        <bd-tag-filter [chosen]="f().tags" [known]="tags.data() ?? []" (tagsChosen)="url.go({ tags: $event })" />
        <span class="bd-with-hint"><label class="bd-check"><input type="checkbox" name="reachable" [ngModel]="f().reachable" (ngModelChange)="url.go({ reachable: $event })" /> Can be reached</label><bd-hint about="reachable" /></span>
        <bd-in-charge-filter [chosen]="f().inCharge" (choose)="url.go({ inCharge: $event })" />
      </div>
      <bd-tag-chips [chosen]="f().tags" (tagsChosen)="url.go({ tags: $event })" />
      @if (f().imported) { <p class="imported"><strong>Only the companies you just imported.</strong> <button type="button" class="bd-btn" (click)="url.go({ imported: null })">Show all companies</button></p> }

      <div class="bar"><div class="bd-tabs views" role="group" aria-label="Show">
        @for (v of views; track v.label) {
          <button type="button" class="bd-tab" [attr.aria-pressed]="f().view === v.view" (click)="url.go({ view: v.view })">{{ v.label }}<span class="count">{{ counts.data()?.[v.count]?.toLocaleString('en-US') }}</span></button>@if (v.hint; as h) { <bd-hint [about]="h" /> }
        }
      </div>
      <label class="order"><span>Order</span>
        <select class="bd-input" name="sort" [ngModel]="sort()" (ngModelChange)="sortBy($event)">
          @for (s of sorts; track s.sort) { <option [ngValue]="s.sort">{{ s.label }}</option> }
        </select></label></div>
      <bd-nearest-note what="companies" [nearest]="sort() === 'nearest'" [only]="!!f().withoutPlace" [page]="stale() ? undefined : list.data()" (show)="url.go({ withoutPlace: $event })" />

      @if (list.problem(); as problem) { <bd-problem [problem]="problem" (retry)="list.reload()" /> }
      @else if (list.data(); as page) {
        <ul class="bd-stack bd-stack--tight" aria-label="Companies" [class.stale]="stale()" [attr.aria-busy]="list.loading()">
          @for (c of page.items; track c.id) {
            <li class="bd-card bd-row">
              <div class="what">
                <div class="name"><a class="bd-row__open" [routerLink]="['/companies', c.id]">{{ c.name }}</a>
                  @if (c.doNotContact) { <span class="bd-chip bd-chip--urgent">Do not contact</span> }
                  @if (c.status !== 1) { <span class="bd-chip bd-chip--plain">{{ status(c.status) }}</span> }</div>
                @if (place(c); as text) { <p class="bd-muted bd-break">{{ text }}</p> }
                @if (c.primaryContact; as p) { <p class="bd-break"><a class="link" [routerLink]="['/people', p.id]">{{ p.name }}</a>@if (p.title) {<span class="bd-muted">, {{ p.title }}</span>}</p> }
                @if (c.nextStep || c.needsNextStep) { <p class="bd-small"><bd-next-step [step]="c.nextStep" /></p> }
                <bd-in-charge [userId]="c.inChargeUserId" />
              </div>
              <div class="bd-actions row-actions">
                <bd-contact-actions class="compact" [who]="{ companyId: c.id }" [methods]="contact(c)" [doNotContact]="c.doNotContact" (contacted)="contacted(c, $event)" (write)="messages.forCompany(c, { personId: $event })" />
                <button type="button" class="bd-btn happened" [attr.aria-label]="'What happened with ' + c.name + '?'" (click)="log.forCompany(c)">What happened?</button>
              </div>
              <bd-icon class="bd-row__more" name="right" />
            </li>
          }
        </ul>
        @if (!page.items.length) {
          <div class="bd-card empty">
            @if (filtered()) { <p>No companies match.</p><button type="button" class="bd-btn" (click)="clear()">Clear the filters</button> }
            @else { <p>No companies yet. Each business you sell to, or would like to, shows up here with its next step.</p>
              <div class="bd-actions"><button type="button" class="bd-btn bd-btn--main" (click)="adding.set(true)">Add your first company</button>
                @if (account.isManager()) { <a class="bd-btn" routerLink="/companies/import">Import a list</a> }</div> }
          </div>
        }
        <bd-pager [page]="f().page" [size]="page.pageSize" [total]="page.totalCount" (go)="turnTo($event)" />
      } @else { <bd-skeletons [count]="6" /> }
    </div>
    @if (adding()) { <bd-company-form (closed)="adding.set(false)" (saved)="added($event)" /> }
    @if (fresh(); as c) { <bd-person-form [firstAt]="c" (closed)="open(c)" (saved)="open(c)" /> }
  `,
  styles: LIST_STYLES,
})
export class CompaniesPage {
  protected readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  protected readonly log = inject(LogService);
  protected readonly messages = inject(MessageService);

  protected readonly views = VIEWS;
  protected readonly url = urlFilters<CompanyFilters>(readCompanyFilters, companyUrlParams);
  protected readonly f = this.url.filters;
  protected readonly adding = signal(false);
  /** Just added: "Who do you talk to there?" */
  protected readonly fresh = signal<Company | null>(null);

  private readonly key = computed(() => `companies ${JSON.stringify(this.f())}`);
  protected readonly list = live(this.key, () => {
    const f = this.f();
    return this.api.companies({ ...companyApiQuery(f), ...companyApiSort(f), ...(f.view ? { view: f.view } : {}), page: f.page, pageSize: PAGE_SIZE });
  });
  protected readonly counts = live(() => `counts ${JSON.stringify(companyApiQuery(this.f()))}`, () => this.api.companyViewCounts(companyApiQuery(this.f())));
  private readonly tagQuery = () => ({ ...companyApiQuery(this.f()), ...(this.f().view ? { view: this.f().view! } : {}) });
  protected readonly tags = live(() => `company tags ${JSON.stringify(this.tagQuery())}`, () => this.api.companyTags(this.tagQuery()));
  protected readonly sorts = SORTS;
  protected readonly sort = computed(() => companySort(this.f()));
  protected readonly filtered = computed(() => this.f().q !== '' || !!this.f().view || !!this.f().tags.length || this.f().reachable || !!this.f().imported || !!this.f().withoutPlace || !!this.f().inCharge);
  protected readonly stale = staleWhileKeyLoads(this.key, this.list.loading);

  protected status = (value: number): string => labelOf(STATUSES, value);
  protected contact = companyContact;
  protected place = (c: Company): string => [c.city, distanceText(c.distanceMiles), c.industry].filter(Boolean).join(' · ');

  protected contacted(company: Company, how: Contacted): void {
    this.log.forCompany(company, how);
  }

  protected clear(): void {
    this.url.go({ q: '', view: null, tags: [], reachable: false, imported: null, withoutPlace: false, inCharge: undefined });
  }

  /** In the URL only when it is not the order this view has anyway. */
  protected sortBy(sort: CompanySort): void {
    this.url.go({ sort: sort === companySort({ ...this.f(), sort: null }) ? null : sort });
  }

  protected turnTo(page: number): void {
    this.url.go({ page });
    window.scrollTo({ top: 0 });
  }

  /** The next thing to know about a new company: who to talk to there. */
  protected added(company: Company): void {
    this.adding.set(false);
    this.fresh.set(company);
  }

  protected open(company: Company): void {
    void this.router.navigate(['/companies', company.id]);
  }
}

@Component({
  selector: 'bd-people',
  imports: [ContactActions, FormsModule, Icon, InCharge, InChargeFilterSelect, NearestNote, NextStepText, PageTitle, Pager, PersonForm, ProblemCard, RouterLink, Skeletons, TagChips, TagFilter],
  template: `
    <div class="bd-stack">
      <div class="top"><bd-title help="people">People</bd-title><button type="button" class="bd-btn bd-btn--main" (click)="adding.set(true)"><bd-icon name="plus" /> New person</button></div>

      <div class="tools">
        <div class="search"><bd-icon name="search" /><input class="bd-input" type="search" name="q" aria-label="Search people" placeholder="Search by name, email, phone or company" autocomplete="off" [ngModel]="url.typed()" (ngModelChange)="url.type($event)" /></div>
        <select class="bd-input" name="status" aria-label="Status" [ngModel]="f().status" (ngModelChange)="url.go({ status: $event })">
          <option [ngValue]="null">Any status</option>
          @for (s of statuses; track s.value) { <option [ngValue]="s.value">{{ s.label }}</option> }
        </select>
        <bd-tag-filter [chosen]="f().tags" [known]="tags.data() ?? []" (tagsChosen)="url.go({ tags: $event })" />
        <bd-in-charge-filter [chosen]="f().inCharge" (choose)="url.go({ inCharge: $event })" />
      </div>
      <bd-tag-chips [chosen]="f().tags" (tagsChosen)="url.go({ tags: $event })" />
      <label class="order"><span>Order</span>
        <select class="bd-input" name="sort" [ngModel]="f().sort ?? 'name'" (ngModelChange)="url.go({ sort: $event === 'name' ? undefined : $event })">
          @for (s of sorts; track s.sort) { <option [ngValue]="s.sort">{{ s.label }}</option> }
        </select></label>
      <bd-nearest-note what="people" [nearest]="f().sort === 'nearest'" [only]="!!f().withoutPlace" [page]="stale() ? undefined : list.data()" (show)="url.go({ withoutPlace: $event })" />

      @if (list.problem(); as problem) { <bd-problem [problem]="problem" (retry)="list.reload()" /> }
      @else if (list.data(); as page) {
        <ul class="bd-stack bd-stack--tight" aria-label="People" [class.stale]="stale()" [attr.aria-busy]="list.loading()">
          @for (p of page.items; track p.id) {
            <li class="bd-card bd-row">
              <div class="what">
                <div class="name"><a class="bd-row__open" [routerLink]="['/people', p.id]">{{ p.name }}</a>
                  @if (p.effectiveDoNotContact) { <span class="bd-chip bd-chip--urgent">Do not contact</span> }
                  @if (p.effectiveStatus !== 1) { <span class="bd-chip bd-chip--plain">{{ status(p.effectiveStatus) }}</span> }</div>
                @if (p.title || p.companyId) {
                  <p class="bd-break">@if (p.title) {<span class="bd-muted">{{ p.title }}@if (p.companyId) {, }</span>}@if (p.companyId) {<a class="link" [routerLink]="['/companies', p.companyId]">{{ p.companyName }}</a>}</p>
                }
                @if (distance(p.distanceMiles); as far) { <p class="bd-muted">{{ far }}</p> }
                @if (p.nextStep || p.needsNextStep) { <p class="bd-small"><bd-next-step [step]="p.nextStep" /></p> }
                <bd-in-charge [userId]="p.inChargeUserId" />
              </div>
              <div class="bd-actions row-actions">
                <bd-contact-actions class="compact" [who]="{ personId: p.id }" [methods]="contact(p)" [doNotContact]="p.effectiveDoNotContact" (contacted)="log.forPerson(p, $event.type)" (write)="messages.forPerson(p)" />
                <button type="button" class="bd-btn happened" [attr.aria-label]="'What happened with ' + p.name + '?'" (click)="log.forPerson(p)">What happened?</button>
              </div>
              <bd-icon class="bd-row__more" name="right" />
            </li>
          }
        </ul>
        @if (!page.items.length) {
          <div class="bd-card empty">
            @if (filtered()) { <p>Nobody matches.</p><button type="button" class="bd-btn" (click)="clear()">Clear the filters</button> }
            @else { <p>Nobody here yet. The people you talk to show up here, with buttons to call or email them.</p>
              <button type="button" class="bd-btn bd-btn--main" (click)="adding.set(true)">Add your first person</button> }
          </div>
        }
        <bd-pager [page]="f().page" [size]="page.pageSize" [total]="page.totalCount" (go)="turnTo($event)" />
      } @else { <bd-skeletons [count]="6" /> }
    </div>
    @if (adding()) { <bd-person-form (closed)="adding.set(false)" (saved)="open($event)" /> }
  `,
  styles: LIST_STYLES,
})
export class PeoplePage {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  protected readonly log = inject(LogService);
  protected readonly messages = inject(MessageService);

  protected readonly statuses = STATUSES;
  protected readonly sorts: { sort: PeopleSort; label: string }[] = [{ sort: 'name', label: 'Name' }, { sort: 'nearest', label: 'Nearest first' }];
  protected readonly url = urlFilters<PeopleFilters>(readPeopleFilters, peopleUrlParams);
  protected readonly f = this.url.filters;
  protected readonly adding = signal(false);

  private readonly key = computed(() => `people ${JSON.stringify(this.f())}`);
  protected readonly list = live(this.key, () => {
    return this.api.people({ ...peopleApiQuery(this.f()), sortBy: this.f().sort ?? 'name', page: this.f().page, pageSize: PAGE_SIZE });
  });
  protected readonly tags = live(() => `people tags ${JSON.stringify(peopleApiQuery(this.f()))}`, () => this.api.peopleTags(peopleApiQuery(this.f())));
  protected readonly filtered = computed(() => this.f().q !== '' || !!this.f().status || !!this.f().tags.length || !!this.f().withoutPlace || !!this.f().inCharge);
  protected readonly stale = staleWhileKeyLoads(this.key, this.list.loading);

  protected status = (value: number): string => labelOf(STATUSES, value);
  protected contact = personContact;
  protected distance = distanceText;

  protected clear(): void {
    this.url.go({ q: '', status: null, tags: [], withoutPlace: false, inCharge: undefined });
  }

  protected turnTo(page: number): void {
    this.url.go({ page });
    window.scrollTo({ top: 0 });
  }

  protected open(person: Person): void {
    void this.router.navigate(['/people', person.id]);
  }
}

/** Dims the old rows while other filters load, but not while the same view refreshes itself after a change. */
function staleWhileKeyLoads(key: Signal<string>, loading: Signal<boolean>): Signal<boolean> {
  const shown = signal('');
  effect(() => {
    const current = key();
    if (!loading()) untracked(() => shown.set(current));
  });
  return computed(() => loading() && shown() !== key());
}
