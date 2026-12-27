import { Component, ElementRef, Injector, afterNextRender, computed, inject, input, linkedSignal, output, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { dayHeading, dueLabel, expiryLabel, todayIn } from '../core/dates';
import { DealService } from '../core/deal.service';
import { live } from '../core/live';
import { Board, BoardColumn, DEAL_STAGES, Deal, OPEN_STAGES, Stage, labelOf } from '../core/models';
import { formatMoney } from '../core/money';
import { ToastService } from '../core/toast.service';
import { DealFilters, dealUrlParams, inChargeApiQuery, readDealFilters } from '../core/url-filters';
import { urlFilters } from '../core/use-url-filters';
import { Pager, ProblemCard, Skeletons } from '../shared/bits';
import { LostForm, NextStepForm, DealForm } from '../shared/deal-forms';
import { Hint, PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';
import { Menu } from '../shared/menu';
import { InCharge, InChargeFilterSelect } from '../shared/team';

const PER_COLUMN = 20;
const LOST_PER_PAGE = 25;

/** The board as it will be once the server has moved the deal: the card is in its new column at once. */
export function withMoved(columns: BoardColumn[], deal: Deal, stage: number): BoardColumn[] {
  const change = (c: BoardColumn, by: 1 | -1, deals: Deal[]): BoardColumn => ({
    ...c,
    deals,
    count: c.count + by,
    total: Math.round((c.total + by * (deal.value ?? 0)) * 100) / 100,
    withoutValue: c.withoutValue + (deal.value === null ? by : 0),
  });
  return columns.map((c) =>
    c.stage === deal.stage ? change(c, -1, c.deals.filter((d) => d.id !== deal.id))
    : c.stage === stage ? change(c, 1, [{ ...deal, stage, isOpen: stage < Stage.Won }, ...c.deals])
    : c);
}

@Component({
  selector: 'bd-deal-card',
  imports: [InCharge, Menu, RouterLink],
  template: `
    @let d = deal();
    <a class="title bd-break" [routerLink]="['/deals', d.id]" draggable="false">{{ d.title }}</a>
    @if (d.companyName ?? d.personName; as who) { <p class="bd-small bd-break">{{ who }}</p> }
    @if (d.inChargeUserId) { <bd-in-charge [userId]="d.inChargeUserId" /> }
    @if (d.value !== null) { <p class="value">{{ money(d.value) }}</p> }
    @if (d.isOpen && d.expiresOn) { <p class="bd-small" [class.bd-urgent]="expiry().urgent">{{ expiry().text }}</p> }
    @if (d.wonUtc && !d.isOpen) { <p class="bd-small bd-muted">Won {{ wonOn() }}</p> }
    @if (d.nextStep; as s) { <p class="bd-small bd-break">Next: {{ s.title }} · <span [class.bd-urgent]="due().urgent">{{ due().text }}</span></p> }
    @else if (d.isOpen) {
      <div class="warn bd-small"><strong class="bd-urgent">No next step</strong><button type="button" class="bd-btn" [attr.aria-label]="'Add one: next step for ' + d.title" (click)="addStep.emit()">Add one</button></div>
    }
    <bd-menu [label]="'Move to: ' + d.title" text="Move to">
      @for (s of targets(); track s.value) { <button type="button" class="bd-btn" (click)="move.emit(s.value)">{{ s.label }}</button> }
    </bd-menu>
  `,
  styles: `
    :host { display: grid; gap: var(--space-1); justify-items: start; }
    .title { display: inline-flex; align-items: center; min-height: var(--tap); margin: -8px 0 -4px; padding: 4px 0; line-height: 1.3; color: var(--text); font-weight: 700; text-decoration: none; }
    .title:hover { text-decoration: underline; }
    .value { font-weight: 700; }
    .warn { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: 0 var(--space-2); justify-self: stretch; margin-top: var(--space-1); padding: var(--space-1) var(--space-1) var(--space-1) var(--space-3); border-radius: var(--radius-control); background: var(--urgent-soft); }
    bd-menu { margin-top: var(--space-1); }
  `,
})
export class DealCard {
  private readonly account = inject(AccountService);
  readonly deal = input.required<Deal>();
  readonly move = output<number>();
  readonly addStep = output<void>();

  protected readonly targets = computed(() =>
    DEAL_STAGES.filter((s) => s.value !== this.deal().stage && (this.deal().isOpen || s.value < Stage.Won)),
  );
  protected readonly expiry = computed(() => expiryLabel(this.deal().expiresOn ?? '', this.account.today()));
  protected readonly due = computed(() => dueLabel(this.deal().nextStep?.dueOn ?? null, this.account.today()));
  protected readonly wonOn = computed(() => dayHeading(todayIn(this.account.timeZone(), new Date(this.deal().wonUtc!)), this.account.today()).replace(/^(Today|Yesterday)$/, (word) => word.toLowerCase()));
  protected money = formatMoney;
}

/** Side by side where there is room; else one stage at a time, with the stages as buttons. */
@Component({
  selector: 'bd-deals',
  imports: [DealCard, DealForm, Hint, Icon, InCharge, InChargeFilterSelect, LostForm, Menu, NextStepForm, PageTitle, Pager, ProblemCard, RouterLink, Skeletons],
  template: `
    <div class="bd-stack">
      <div class="top"><bd-title help="deals">Deals</bd-title><button type="button" class="bd-btn bd-btn--main" (click)="adding.set(true)"><bd-icon name="plus" /> New deal</button></div>
      <div class="bd-tabs" role="group" aria-label="Show">
        <button type="button" class="bd-tab" [attr.aria-pressed]="!f().lost" (click)="url.go({ lost: false })">Open and won</button>
        <button type="button" class="bd-tab" [attr.aria-pressed]="f().lost" (click)="url.go({ lost: true })">Lost</button><bd-hint about="stages" />
      </div>
      <bd-in-charge-filter [chosen]="f().inCharge" (choose)="url.go({ inCharge: $event })" />

      @if (f().lost) {
        @if (lost.problem(); as problem) { <bd-problem [problem]="problem" (retry)="lost.reload()" /> }
        @else if (lost.data(); as page) {
          <ul class="bd-stack bd-stack--tight" aria-label="Lost deals">
            @for (d of page.items; track d.id) {
              <li class="bd-card lost">
                <div><a class="name bd-break" [routerLink]="['/deals', d.id]">{{ d.title }}</a>
                  <p class="bd-small bd-muted bd-break">{{ about(d) }}</p>
                  <bd-in-charge [userId]="d.inChargeUserId" />
                  @if (d.lostReason) { <p class="bd-break">{{ d.lostReason }}</p> }</div>
                <bd-menu [label]="'Reopen: ' + d.title" text="Reopen">
                  @for (s of open; track s.value) { <button type="button" class="bd-btn" (click)="reopen(d, s.value)">{{ s.label }}</button> }
                </bd-menu>
              </li>
            } @empty { <li class="bd-card empty">@if (f().inCharge) { <p>Nothing matches.</p> } @else { <p>No lost deals. When a customer says no for good, you mark the deal lost and write why. It stays here.</p> }<button type="button" class="bd-btn" (click)="url.go({ lost: false })">See open deals</button></li> }
          </ul>
          <bd-pager [page]="f().page" [size]="page.pageSize" [total]="page.totalCount" (go)="url.go({ page: $event })" />
        } @else { <bd-skeletons /> }
      } @else if (board.problem(); as problem) { <bd-problem [problem]="problem" (retry)="board.reload()" /> }
      @else if (columns(); as all) {
        @if (noDeals()) {
          <div class="bd-card empty"><p>No deals yet. A deal is one job or sale you hope to win, like “New website, $4,800”. It moves from left to right until it is won or lost.</p>
            <button type="button" class="bd-btn bd-btn--main" (click)="adding.set(true)">Add your first deal</button></div>
        }
        <div class="stages" role="group" aria-label="Stage">
          @for (c of all; track c.stage) {
            <button type="button" class="bd-tab" [attr.aria-pressed]="f().stage === c.stage" (click)="url.go({ stage: c.stage }, true)">{{ label(c.stage) }}<span class="bd-small">{{ c.count.toLocaleString('en-US') }}</span></button>
          }
        </div>
        <div class="board">
          @for (c of all; track c.stage) {
            <section [attr.aria-label]="label(c.stage)" [class.current]="f().stage === c.stage" [class.over]="over() === c.stage"
              (dragover)="dragOver($event, c.stage)" (dragleave)="dragLeave($event, c.stage)" (drop)="drop($event, c.stage)">
              <div class="head">
                <h2 tabindex="-1">{{ label(c.stage) }} <span class="count" [attr.aria-label]="c.count === 1 ? '1 deal' : c.count + ' deals'">{{ c.count.toLocaleString('en-US') }}</span></h2>
                <p class="total">{{ money(c.total) }}</p>
                @if (c.withoutValue) { <p class="bd-small bd-muted">{{ c.withoutValue.toLocaleString('en-US') }} without a value</p> }
                @if (c.stage === won) { <p class="bd-small bd-muted">Last {{ board.data()!.wonWithinDays }} days</p> }
              </div>
              <ul class="bd-stack bd-stack--tight">
                @for (d of c.deals; track d.id) {
                  <li class="bd-card" [id]="'deal-' + d.id" [class.dragged]="dragged()?.id === d.id" [attr.draggable]="canDrag || null" (dragstart)="dragStart($event, d)" (dragend)="dragEnd()">
                    <bd-deal-card [deal]="d" (move)="moveTo(d, $event)" (addStep)="addingStep.set(d)" />
                  </li>
                } @empty { <li class="bd-muted bd-small none">No deals here.</li> }
              </ul>
              @if (c.hasMore) { <button type="button" class="bd-btn bd-btn--block" [disabled]="board.loading()" [attr.aria-label]="'Show more: ' + label(c.stage)" (click)="showMore(c.stage)">Show more</button> }
            </section>
          }
        </div>
      } @else { <bd-skeletons /> }
    </div>
    @if (adding()) { <bd-deal-form (closed)="adding.set(false)" /> }
    @if (addingStep(); as d) { <bd-next-step-form [deal]="d" (closed)="addingStep.set(null)" /> }
    @if (losing(); as d) { <bd-lost-form [deal]="d" (closed)="losing.set(null)" /> }
  `,
  styles: `
    .top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-3); }
    .stages { display: flex; flex-wrap: wrap; gap: var(--space-1); }
    .board { display: grid; gap: var(--space-3); }
    section { display: grid; gap: var(--space-3); align-content: start; min-width: 0; border-radius: var(--radius); }
    .head { padding: 0 var(--space-1); }
    .head h2:focus-visible { outline: none; }
    .count { color: var(--muted); font-weight: 600; }
    .total { font-weight: 700; }
    .empty { display: grid; gap: var(--space-3); justify-items: start; }
    .none { padding: var(--space-3) var(--space-1); }
    .lost { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-3); }
    .lost > div { flex: 1 1 240px; min-width: 0; }
    .name { display: inline-flex; align-items: center; min-height: var(--tap); color: var(--text); font-weight: 700; }
    @media (max-width: 1199px) { section:not(.current) { display: none; } }
    @media (min-width: 1200px) {
      .stages { display: none; }
      .board { grid-template-columns: repeat(5, minmax(0, 1fr)); gap: var(--space-2); }
      section { padding: var(--space-2); border: 2px solid transparent; background: var(--hover); }
      section .bd-card { padding: var(--space-3); }
      section.over { border-color: var(--accent); background: var(--accent-soft); }
      [draggable] { cursor: grab; }
      .dragged { opacity: 0.5; }
    }
  `,
})
export class DealsPage {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly deals = inject(DealService);
  private readonly toasts = inject(ToastService);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly url = urlFilters<DealFilters>(readDealFilters, dealUrlParams);
  protected readonly f = this.url.filters;
  protected readonly won = Stage.Won;
  protected readonly open = OPEN_STAGES;
  protected money = formatMoney;
  protected label = (stage: number): string => labelOf(DEAL_STAGES, stage);

  protected readonly adding = signal(false);
  protected readonly addingStep = signal<Deal | null>(null);
  protected readonly losing = signal<Deal | null>(null);

  /** How many pages of cards each column shows, once someone asked for more. */
  private readonly pages = signal<Record<number, number>>({});
  protected readonly board = live(() => `board ${JSON.stringify(this.pages())} ${this.f().inCharge ?? ''}`, () => this.load());
  /** What the server sent, or what it is about to send while a card is moving. */
  protected readonly columns = linkedSignal(() => this.board.data()?.columns);
  protected readonly noDeals = computed(() => !this.f().inCharge && this.columns()?.every((c) => !c.count));

  protected readonly lost = live(
    () => `lost ${this.f().lost} ${this.f().page} ${this.f().inCharge ?? ''}`,
    async () => (this.f().lost ? this.api.deals({ stage: Stage.Lost, page: this.f().page, pageSize: LOST_PER_PAGE, ...inChargeApiQuery(this.f()) }) : undefined),
  );

  protected about(d: Deal): string {
    const day = d.lostUtc ? dayHeading(todayIn(this.account.timeZone(), new Date(d.lostUtc)), this.account.today()) : '';
    return [d.companyName ?? d.personName, d.value === null ? null : formatMoney(d.value), `Lost: ${day}`].filter(Boolean).join(' · ');
  }

  private async load(): Promise<Board> {
    const whose = inChargeApiQuery(this.f());
    const more = Object.entries(this.pages()).flatMap(([stage, pages]) =>
      Array.from({ length: pages - 1 }, (_, i) => this.api.board({ stage, page: i + 2, pageSize: PER_COLUMN, ...whose })),
    );
    const [first, ...rest] = await Promise.all([this.api.board({ pageSize: PER_COLUMN, ...whose }), ...more]);
    const columns = first.columns.map((column) => {
      const parts = [column, ...rest.flatMap((b) => b.columns).filter((c) => c.stage === column.stage)];
      const byId = new Map(parts.flatMap((p) => p.deals).map((d) => [d.id, d])); // a deal moved between two pages comes twice
      return { ...column, deals: [...byId.values()], hasMore: parts.at(-1)!.hasMore };
    });
    return { ...first, columns };
  }

  protected showMore(stage: number): void {
    this.pages.update((all) => ({ ...all, [stage]: (all[stage] ?? 1) + 1 }));
  }

  protected async moveTo(deal: Deal, stage: number): Promise<void> {
    if (stage === deal.stage) return;
    if (stage === Stage.Lost) return this.losing.set(deal);
    const before = this.columns()!;
    this.columns.set(withMoved(before, deal, stage));
    this.focusCard(deal.id);
    try {
      await this.deals.moveTo(deal, stage);
    } catch (error) {
      this.columns.set(before);
      this.focusCard(deal.id);
      this.toasts.failed(error, `“${deal.title}” was not moved.`);
      this.api.refresh(); // it probably changed somewhere else
    }
  }

  protected async reopen(deal: Deal, stage: number): Promise<void> {
    try {
      await this.deals.moveTo(deal, stage);
    } catch (error) {
      this.toasts.failed(error);
    }
  }

  /** The card's button went with it: the keyboard follows the card, or stays in the column when only one is shown. */
  private focusCard(id: string): void {
    afterNextRender(() => {
      const link = document.querySelector<HTMLElement>(`#deal-${id} a`);
      (link?.offsetParent ? link : this.host.nativeElement.querySelector<HTMLElement>('.current h2'))?.focus({ preventScroll: true });
    }, { injector: this.injector });
  }

  // ---- Dragging: only with a mouse and the columns side by side. Everywhere else there is "Move to".
  protected readonly canDrag = matchMedia('(min-width: 1200px) and (pointer: fine)').matches;
  protected readonly dragged = signal<Deal | null>(null);
  protected readonly over = signal<number | null>(null);

  protected dragStart(event: DragEvent, deal: Deal): void {
    this.dragged.set(deal);
    event.dataTransfer!.effectAllowed = 'move';
    event.dataTransfer!.setData('text/plain', deal.title);
  }

  protected dragOver(event: DragEvent, stage: number): void {
    const deal = this.dragged();
    if (!deal || deal.stage === stage) return;
    event.preventDefault(); // "may be dropped here"
    this.over.set(stage);
  }

  protected dragLeave(event: DragEvent, stage: number): void {
    const inside = (event.currentTarget as HTMLElement).contains(event.relatedTarget as Node | null);
    if (!inside && this.over() === stage) this.over.set(null);
  }

  protected drop(event: DragEvent, stage: number): void {
    event.preventDefault();
    const deal = this.dragged();
    this.dragEnd();
    if (deal) void this.moveTo(deal, stage);
  }

  protected dragEnd(): void {
    this.dragged.set(null);
    this.over.set(null);
  }
}
