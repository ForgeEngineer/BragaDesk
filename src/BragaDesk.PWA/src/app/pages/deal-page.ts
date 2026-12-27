import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { dayHeading, expiryLabel, formatDate, todayIn } from '../core/dates';
import { DealService } from '../core/deal.service';
import { httpUrl, shortUrl } from '../core/links';
import { live } from '../core/live';
import { LogService } from '../core/log.service';
import { DEAL_STAGES, Deal, OPEN_STAGES, Stage, labelOf } from '../core/models';
import { formatMoney } from '../core/money';
import { ToastService } from '../core/toast.service';
import { ProblemCard, Skeletons } from '../shared/bits';
import { DealForm, LostForm } from '../shared/deal-forms';
import { Hint, PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';
import { Menu } from '../shared/menu';
import { HistoryCard, TasksCard } from '../shared/record-cards';
import { InCharge } from '../shared/team';
import { PAGE_STYLES, deleteRecord } from './record-pages';

@Component({
  selector: 'bd-deal-page',
  imports: [DealForm, FormsModule, Hint, HistoryCard, Icon, InCharge, LostForm, Menu, PageTitle, ProblemCard, RouterLink, Skeletons, TasksCard],
  template: `
    @if (deal.data(); as d) {
      <div class="bd-stack">
        <a class="back" routerLink="/deals"><bd-icon name="left" [size]="18" /> Deals</a>
        <section class="bd-card head" [attr.aria-label]="d.title">
          <div class="title">
            <div><bd-title help="deal">{{ d.title }}</bd-title>
              <p class="with bd-break">
                @if (d.companyId && d.companyName) { <a [routerLink]="['/companies', d.companyId]">{{ d.companyName }}</a> }
                @if (d.personId && d.personName) { <a [routerLink]="['/people', d.personId]">{{ d.personName }}</a> }
              </p><bd-in-charge [userId]="d.inChargeUserId" /></div>
            <div class="bd-actions">
              <button type="button" class="bd-btn" (click)="editing.set(true)"><bd-icon name="edit" [size]="18" /> Edit</button>
              @if (account.isManager()) { <button type="button" class="bd-btn bd-btn--icon" aria-label="Delete deal" (click)="remove(d)"><bd-icon name="trash" [size]="18" /></button> }
            </div>
          </div>
          @if (d.isOpen) {
            <span class="bd-with-hint"><label class="stage"><span>Stage</span>
              <select class="bd-input" name="stage" [ngModel]="d.stage" (ngModelChange)="act(d, $event)">@for (s of open; track s.value) { <option [ngValue]="s.value">{{ s.label }}</option> }</select>
            </label><bd-hint about="stages" /></span>
          } @else {
            <p class="bd-break"><strong>{{ label(d.stage) }}</strong> {{ closedOn(d) }}@if (d.lostReason) {: {{ d.lostReason }}}</p>
          }
          @if (lead.data(); as l) {
            <div class="lead"><p class="bd-break">{{ l.name }} is still listed as a lead.</p><button type="button" class="bd-btn bd-btn--main" (click)="deals.markCustomer(l)">Mark as customer</button></div>
          }
          <div class="bd-actions">
            <button type="button" class="bd-btn" [class.bd-btn--main]="!lead.data()" (click)="log.forDeal(d, company.data()?.company ?? null, person.data() ?? null)" [disabled]="company.loading() || person.loading()">What happened?</button>
            @if (d.isOpen) {
              <button type="button" class="bd-btn" [disabled]="busy()" (click)="act(d, won)">Mark won</button>
              <button type="button" class="bd-btn" (click)="losing.set(true)">Mark lost</button>
            } @else {
              <bd-menu label="Reopen: choose the stage" text="Reopen">
                @for (s of open; track s.value) { <button type="button" class="bd-btn" (click)="act(d, s.value)">{{ s.label }}</button> }
              </bd-menu>
            }
          </div>
        </section>

        <div class="columns">
          <div class="bd-stack">
            <bd-tasks-card [dealId]="d.id" />
            <bd-history-card [dealId]="d.id" />
          </div>
          <div class="bd-stack side">
            <section class="bd-card" aria-label="Details">
              <div class="bd-card__head"><h2>Details</h2></div>
              <dl>
                <div><dt>Value</dt><dd>@if (d.value !== null) { {{ money(d.value) }} } @else { <span class="bd-muted">Not written yet</span> }</dd></div>
                @if (d.expiresOn; as day) { <div><dt>Quote</dt><dd [class.bd-urgent]="d.isOpen && expiry(day).urgent">{{ expiry(day).text }}</dd></div> }
                @if (d.expectedCloseOn; as day) { <div><dt>Closes</dt><dd>{{ date(day) }} (expected)</dd></div> }
                @if (d.proposalUrl; as v) { <div><dt>Proposal</dt><dd class="bd-break">@if (web(v); as href) { <a [href]="href" target="_blank" rel="noopener noreferrer">{{ short(v) }}</a> } @else { {{ v }} }</dd></div> }
              </dl>
            </section>
          </div>
        </div>
      </div>
      @if (editing()) { <bd-deal-form [deal]="d" (closed)="editing.set(false)" /> }
      @if (losing()) { <bd-lost-form [deal]="d" (closed)="losing.set(false)" /> }
    } @else if (deal.problem(); as problem) {
      @if (problem.status === 404) {
        <div class="bd-stack"><bd-title help="not-found">We can't find this deal</bd-title><p>It may have been deleted, or the link is wrong.</p><p><a class="bd-btn bd-btn--main" routerLink="/deals">See all deals</a></p></div>
      } @else { <bd-problem [problem]="problem" (retry)="deal.reload()" /> }
    } @else { <bd-skeletons /> }
  `,
  styles: [PAGE_STYLES, `
    .with { display: flex; flex-wrap: wrap; gap: 0 var(--space-4); }
    .with a { display: inline-flex; align-items: center; min-height: var(--tap); font-weight: 600; }
    .stage { display: inline-flex; align-items: center; gap: var(--space-2); font-weight: 600; }
    .stage select { width: auto; }
    .lead { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2); padding: var(--space-3); border-radius: var(--radius-control); background: var(--accent-soft); font-weight: 600; }
  `],
})
export class DealPage {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly router = inject(Router);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  protected readonly deals = inject(DealService);
  protected readonly log = inject(LogService);

  readonly id = input.required<string>();
  protected readonly deal = live(() => `deal ${this.id()}`, () => this.api.deal(this.id()), { fresh: true });
  // Who it is with, for "What happened?". A name that is missing means the record was deleted: don't ask for it.
  private readonly companyId = computed(() => (this.deal.data()?.companyName ? this.deal.data()!.companyId : null));
  private readonly personId = computed(() => (this.deal.data()?.personName ? this.deal.data()!.personId : null));
  protected readonly company = live(() => `deal company ${this.companyId()}`, async () => (this.companyId() ? this.api.company(this.companyId()!) : undefined), { fresh: true });
  protected readonly person = live(() => `deal person ${this.personId()}`, async () => (this.personId() ? this.api.person(this.personId()!) : undefined), { fresh: true });
  /** Won, and they are still a lead: offered here until it is done. */
  protected readonly lead = live(
    () => `deal lead ${this.id()} ${this.deal.data()?.stage}`,
    async () => {
      const deal = this.deal.data();
      return deal?.stage === Stage.Won && (deal.companyName || deal.personName) ? this.deals.leadOf(deal) : null;
    },
    { fresh: true },
  );

  protected readonly editing = signal(false);
  protected readonly losing = signal(false);
  protected readonly busy = signal(false);
  protected readonly open = OPEN_STAGES;
  protected readonly won = Stage.Won;
  protected money = formatMoney;
  protected web = httpUrl;
  protected short = shortUrl;
  protected label = (stage: number): string => labelOf(DEAL_STAGES, stage);
  protected expiry = (day: string) => expiryLabel(day, this.account.today());
  protected date = (day: string): string => formatDate(day, this.account.today());

  protected closedOn(d: Deal): string {
    const utc = d.wonUtc ?? d.lostUtc;
    return utc ? `· ${dayHeading(todayIn(this.account.timeZone(), new Date(utc)), this.account.today())}` : '';
  }

  protected async act(deal: Deal, stage: number): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.deals.moveTo(deal, stage);
    } catch (error) {
      this.toasts.failed(error);
      this.api.refresh();
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(deal: Deal): Promise<void> {
    const sure = await this.confirm.ask({ title: `Delete ${deal.title}?`, text: 'It disappears from the board and the totals. To keep it on record, mark it as lost instead.', yes: 'Delete deal' });
    if (sure) await deleteRecord(deal.title, () => this.api.deleteDeal(deal.id), () => this.router.navigateByUrl('/deals'), this.confirm, this.toasts);
  }
}
