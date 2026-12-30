import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { addDays, dueLabel } from '../core/dates';
import { distanceText } from '../core/distance';
import { companyContact, contactAt } from '../core/links';
import { live } from '../core/live';
import { LogService } from '../core/log.service';
import { MessageService } from '../core/message.service';
import { ActivityType, Company, NOT_INTERESTED, NewContacts, Reason, TodayItem, TodayReason } from '../core/models';
import { ReplyService } from '../core/reply.service';
import { TaskFormService } from '../core/task-form.service';
import { ToastService } from '../core/toast.service';
import { PAGE, TodayService } from '../core/today.service';
import { ProblemCard, Skeletons } from '../shared/bits';
import { WelcomeService } from '../core/welcome.service';
import { CheckLine } from '../shared/check-line';
import { DemoGuide } from '../shared/demo-guide';
import { GettingStartedList } from '../shared/getting-started';
import { Hint, PageTitle } from '../shared/help';
import { CaptureBox } from '../shared/capture-panel';
import { ContactActions } from '../shared/contact-actions';
import { Icon } from '../shared/icon';
import { Menu } from '../shared/menu';
import { InCharge } from '../shared/team';
import { MainAction, mainAction } from './today-actions';

/** Most the API gives at once. */
const MAX_TAKE = 200;
const MAX_MORE_NEW = 100;

/** One item: what it is about, why, and everything one can do about it. `first` is the large "Do this first" card. */
@Component({
  selector: 'bd-today-item',
  imports: [ContactActions, Hint, Icon, InCharge, Menu, NgTemplateOutlet, RouterLink],
  template: `
    @let it = item();
    @let top = it.reasons[0];
    <div class="what">
      @if (link(); as to) { <p class="name"><a class="bd-break" [routerLink]="to">{{ it.name }}</a>@if (withWhom(); as who) { <span class="bd-muted bd-break"> · {{ who }}</span> }</p> }
      <p class="why bd-break" [class.name]="!link()">{{ top.text }}</p>
      @if (top.excerpt) { <p class="said bd-break">“{{ top.excerpt }}”</p> }
      @if (link() && saysWhose()) { <bd-in-charge [userId]="(it.company ?? it.person)?.inChargeUserId" /> }
      @if (it.reasons.length > 1) {
        <ul class="also bd-small" aria-label="Also">
          @for (r of it.reasons.slice(1); track $index) {
            <li><span class="bd-break">{{ r.text }}</span>@if (r.taskId) { <button type="button" class="bd-btn bd-btn--quiet" [disabled]="busy()" [attr.aria-label]="'Done: ' + r.text" (click)="done.emit(r)">Done</button> }</li>
          }
        </ul>
      }
    </div>

    <div class="bd-actions">
      @switch (main()) {
        @case ('reply') { <button type="button" class="bd-btn bd-btn--main" [attr.aria-label]="'Reply to ' + (withWhom() ?? it.name)" (click)="replies.answer(top.replyId!)"><bd-icon name="mail" [size]="18" /> Reply</button> }
        @case ('address') { <a class="bd-btn bd-btn--main" [routerLink]="it.person ? ['/people', it.person.id] : link()" [attr.aria-label]="'Fix the address: ' + it.name">Fix the address</a> }
        @case ('done') { <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" [attr.aria-label]="'Done: ' + top.text" (click)="done.emit(top)"><bd-icon name="check" [size]="18" /> Done</button> }
        @case ('write') { <button type="button" class="bd-btn bd-btn--main" [attr.aria-label]="'Write message to ' + it.name" (click)="write()"><bd-icon name="edit" [size]="18" /> Write message</button> }
        @case ('deal') { <a class="bd-btn bd-btn--main" [routerLink]="['/deals', top.dealId]" [attr.aria-label]="dealWord() + ': ' + it.name">{{ dealWord() }}</a> }
        @case ('later') { <ng-container [ngTemplateOutlet]="snoozeMenu" [ngTemplateOutletContext]="{ text: 'Try later' }" />
          <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'Let it go: ' + it.name" (click)="letGo.emit()">Let it go</button> }
      }
      @if (top.replyId; as id) { <button type="button" class="bd-btn" [attr.aria-label]="'Read the message: ' + it.name" (click)="replies.open(id)">Read the message</button> }
      @if (it.canContact) {
        <bd-contact-actions [who]="{ companyId: it.company?.id, personId: it.company ? null : it.person?.id }" [class.compact]="!first()" [methods]="methods()" [doNotContact]="false" [main]="mainContact()" (contacted)="log($event.type, $event.personId)" (write)="write($event)" />
      }
      @if (link()) {
        <button type="button" class="bd-btn" [class.bd-btn--main]="main() === 'log'" [attr.aria-label]="'What happened? ' + it.name" (click)="log()">What happened?</button>
      }
      @if (top.lastMessageId) {
        <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'No reply needed: ' + it.name" (click)="noReply.emit()">No reply needed</button>@if (first()) { <bd-hint about="no-reply-needed" /> }
      }
      <span class="rest">
      @if (main() !== 'later') { <ng-container [ngTemplateOutlet]="snoozeMenu" [ngTemplateOutletContext]="{ text: 'Snooze' }" /> @if (first()) { <bd-hint about="snooze" /> } }
      @if (link(); as to) {
        <bd-menu [label]="'More for: ' + it.name" icon="more">
          @if (it.canContact && main() !== 'write') { <button type="button" class="bd-btn" (click)="write()">Write message</button> }
          @if (top.dealId && main() !== 'deal') { <a class="bd-btn" [routerLink]="['/deals', top.dealId]">Open the deal</a> }
          <a class="bd-btn" [routerLink]="to">Open</a>
        </bd-menu>
      }
      </span>
    </div>

    <ng-template #snoozeMenu let-text="text">
      <bd-menu [label]="text + ': ' + it.name" [text]="text" [strong]="text !== 'Snooze'">
        <button type="button" class="bd-btn" (click)="snooze.emit(1)">Tomorrow</button>
        <button type="button" class="bd-btn" (click)="snooze.emit(3)">In 3 days</button>
        <button type="button" class="bd-btn" (click)="snooze.emit(7)">Next week</button>
      </bd-menu>
    </ng-template>
  `,
  styles: `
    :host { display: grid; gap: var(--space-3); min-width: 0; scroll-margin: calc(84px + var(--demo-line, 0px)) 0 calc(var(--bottom-nav) + var(--space-4)); }
    .name { font-weight: 700; }
    .name a { display: inline-block; padding: 10px 0; margin: -10px 0; color: var(--text); }
    .name .bd-muted { font-weight: 500; }
    .said { margin-top: var(--space-1); color: var(--muted); }
    .also { margin-top: var(--space-1); color: var(--muted); }
    /* Together on the next line when there is no room, so "..." is never alone. */
    .rest { display: inline-flex; align-items: center; gap: var(--space-2); }
    .rest:empty { display: none; }
    .also li { display: flex; flex-wrap: wrap; align-items: center; gap: 0 var(--space-2); }
    :host(.first) .name { font-size: 22px; line-height: 1.3; }
    :host(.first) .why:not(.name) { font-size: 18px; margin-top: var(--space-1); }
    @media (min-width: 1100px) {
      :host(.beside) { grid-template-columns: minmax(0, 1fr) auto; align-items: center; }
    }
  `,
  // Buttons beside the text only when the text is short; otherwise they squeeze it.
  // It can get the focus, when the one before it is gone.
  host: {
    '[class.beside]': '!first() && item().reasons.length === 1 && !item().reasons[0].replyId',
    role: 'group',
    tabindex: '-1',
    '[attr.aria-label]': 'item().name',
    '[attr.data-item]': 'item().id',
  },
})
export class TodayItemView {
  private readonly logs = inject(LogService);
  private readonly messages = inject(MessageService);
  protected readonly replies = inject(ReplyService);

  readonly item = input.required<TodayItem>();
  readonly first = input(false);
  readonly busy = input(false);
  readonly done = output<TodayReason>();
  readonly snooze = output<number>();
  readonly letGo = output<void>();
  readonly noReply = output<void>();

  private readonly ways = computed(() => contactAt(this.item().company, this.item().person));
  private readonly action = computed<MainAction>(() => mainAction(this.item(), this.ways()));
  /** "Reply" already is the email to them, and an address that doesn't work is not worth a button. */
  protected readonly methods = computed(() => (this.main() === 'reply' || this.main() === 'address' ? { ...this.ways(), email: null } : this.ways()));
  protected readonly main = computed(() => (typeof this.action() === 'string' ? this.action() : 'contact'));
  protected readonly mainContact = computed(() => {
    const action = this.action();
    return typeof action === 'string' ? null : action.contact;
  });
  protected readonly dealWord = computed(() => (this.item().reasons[0].reason === Reason.DealWon ? 'Plan the first step' : 'Open the deal'));
  /** Null for a task on its own. */
  protected readonly link = computed(() => {
    const { company, person } = this.item();
    return company ? ['/companies', company.id] : person ? ['/people', person.id] : null;
  });
  private readonly account = inject(AccountService);
  /** In the user's own list only what a teammate is in charge of needs a name. */
  readonly everybody = input(false);
  protected readonly saysWhose = computed(() => {
    const userId = (this.item().company ?? this.item().person)?.inChargeUserId;
    return this.everybody() || (!!userId && userId !== this.account.me()?.userId);
  });
  protected readonly withWhom = computed(() => (this.item().company ? this.item().person?.name : null));

  protected log(type?: ActivityType, personId?: string): void {
    const { company, person } = this.item();
    if (company) this.logs.forCompany(company, { type, personId: personId ?? person?.id, people: person ? [person] : undefined });
    else if (person) this.logs.forPerson(person, type);
  }

  protected write(personId?: string): void {
    const { company, person } = this.item();
    if (company) this.messages.forCompany(company, { person, personId });
    else if (person) this.messages.forPerson(person);
  }
}

/** The few companies to contact for the first time today. Never mixed into the list above. */
@Component({
  selector: 'bd-new-contacts',
  imports: [ContactActions, Hint, RouterLink],
  template: `
    @let n = contacts();
    <div class="bd-card__head"><h2 id="new-people">New people to contact</h2>
      <span class="bd-muted bd-small">{{ n.madeToday }} of {{ n.daily }} today</span></div>
    @if (n.companies.length) {
      <ul class="bd-divided">
        @for (c of n.companies; track c.id) {
          <li>
            <div class="what"><p><a class="bd-break" [routerLink]="['/companies', c.id]">{{ c.name }}</a></p>
              @if (about(c); as text) { <p class="bd-muted bd-small bd-break">{{ text }}</p> }</div>
            <div class="bd-actions">
              <bd-contact-actions class="compact" [who]="{ companyId: c.id }" [methods]="methods(c)" [doNotContact]="false" (contacted)="logs.forCompany(c, $event)" (write)="messages.forCompany(c, { personId: $event })" />
              <button type="button" class="bd-btn" [attr.aria-label]="'Write message to ' + c.name" (click)="messages.forCompany(c)">Write message</button>
              <button type="button" class="bd-btn" [attr.aria-label]="'What happened? ' + c.name" (click)="logs.forCompany(c)">What happened?</button>
              <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'Not a fit: ' + c.name" (click)="notFit.emit(c)">Not a fit</button>@if ($first) { <bd-hint about="not-a-fit" /> }
              <button type="button" class="bd-btn" [disabled]="busy()" [attr.aria-label]="'Skip for now: ' + c.name" (click)="skip.emit(c)">Skip for now</button>@if ($first) { <bd-hint about="skip" /> }
            </div>
          </li>
        }
      </ul>
    } @else if (n.remaining > 0 || n.doneForToday) {
      <div class="done"><p><strong>Done for today.</strong> {{ n.madeToday === 1 ? '1 first contact made.' : n.madeToday + ' first contacts made.' }}</p>
        @if (n.remaining > 0) { <button type="button" class="bd-btn" (click)="more.emit()">Show 5 more</button> }</div>
    } @else {
      <p>Nobody new to suggest{{ n.focusTags.length ? ' with the tags ' + n.focusTags.join(', ') : '' }}.
        @if (n.focusTags.length && account.isManager()) { <a class="inline" routerLink="/settings">Change the tags in Settings</a> }</p>
    }
  `,
  styles: `
    li { display: grid; gap: var(--space-2) var(--space-3); padding: var(--space-3) 0; }
    .what a { display: inline-block; padding: 10px 0; margin: -10px 0; font-weight: 700; color: var(--text); }
    .done { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-3); }
    .inline { display: inline-block; padding: 12px 0; margin: -12px 0; }
  `,
})
export class NewContactsView {
  protected readonly account = inject(AccountService);
  protected readonly logs = inject(LogService);
  protected readonly messages = inject(MessageService);
  readonly contacts = input.required<NewContacts>();
  readonly busy = input(false);
  readonly notFit = output<Company>();
  readonly skip = output<Company>();
  readonly more = output<void>();

  protected methods = companyContact;
  protected about = (c: Company): string => [c.primaryContact?.name, c.city, distanceText(c.distanceMiles), c.industry].filter(Boolean).join(' · ');
}

/** The home screen: what needs you today, and what to do first. One call loads all of it. */
@Component({
  selector: 'bd-today',
  imports: [CaptureBox, CheckLine, DemoGuide, GettingStartedList, Hint, Icon, NewContactsView, PageTitle, ProblemCard, RouterLink, Skeletons, TodayItemView],
  template: `
    <div class="bd-stack page">
      <div class="top"><bd-title help="today">{{ page.data()?.greeting ?? 'Today' }}</bd-title>
        @if (page.data()?.headline; as line) { <p class="line bd-break">{{ line }}</p> }
        <bd-check-line />
        @if (account.isTeam() && page.data(); as today) {
          <div class="bd-tabs whose" role="group" aria-label="Whose list">
            <button type="button" class="bd-tab" [attr.aria-pressed]="!today.showsEverybody" [disabled]="choosing()" (click)="show(false)">Mine</button>
            <button type="button" class="bd-tab" [attr.aria-pressed]="!!today.showsEverybody" [disabled]="choosing()" (click)="show(true)">Everybody</button><bd-hint about="mine" />
          </div>
        }</div>
      @if (welcome.showsGettingStarted()) { @if (account.me()?.demo?.hasSampleData) { <bd-demo-guide /> } @else { <bd-getting-started /> } }
      <div class="bd-card write"><bd-capture-box [onToday]="true" />
        <div class="task"><button type="button" class="bd-btn" (click)="tasks.open()"><bd-icon name="plus" [size]="18" /> Add a task</button><p class="bd-muted bd-small">Something to do on a day, with or without a customer.</p></div></div>

      @if (page.data(); as today) {
        @if (items(); as list) {
          @if (list[0]; as it) {
            <section class="bd-card urgent" aria-labelledby="first"><h2 id="first" class="bd-urgent">Do this first</h2>
              <bd-today-item class="first" [first]="true" [everybody]="!!today.showsEverybody" [item]="it" [busy]="busy()" (done)="done(it, $event)" (snooze)="snooze(it, $event)" (letGo)="letGo(it)" (noReply)="noReply(it)" /></section>
          } @else if (!today.total) {
            <section class="bd-card caught" aria-label="Nothing to do"><h2>You're all caught up</h2><p class="bd-muted">Nothing needs you right now. Here you will see who to call or write next: people who replied, tasks for today, and follow-ups.</p>
              <div class="bd-actions"><a class="bd-btn" routerLink="/companies">Open Companies</a></div></section>
          }
          @if (list.length > 1) {
            <section class="bd-card" aria-labelledby="then"><div class="bd-card__head"><h2 id="then">Then</h2></div>
              <ul class="bd-divided">
                @for (it of list.slice(1); track it.id) {
                  <li><bd-today-item [everybody]="!!today.showsEverybody" [item]="it" [busy]="busy()" (done)="done(it, $event)" (snooze)="snooze(it, $event)" (letGo)="letGo(it)" (noReply)="noReply(it)" /></li>
                }
              </ul>
              @if (today.total > today.items.length && today.items.length < maxTake) {
                <button type="button" class="bd-btn bd-btn--block" (click)="service.take.set(Math.min(maxTake, service.take() + step))">Show more ({{ today.total - today.items.length }} left)</button>
              }
            </section>
          }
        }
        @if (today.newContacts; as fresh) {
          <section class="bd-card" aria-labelledby="new-people"><bd-new-contacts [contacts]="visible(fresh)" [busy]="busy()" (notFit)="notFit(fresh, $event)" (skip)="skip($event)" (more)="showMoreNew(fresh)" /></section>
        }
        <p class="bd-muted week bd-break">{{ today.week }}</p>
      } @else if (page.problem(); as problem) { <bd-problem [problem]="problem" (retry)="page.reload()" /> }
      @else { <bd-skeletons [count]="3" /> }
    </div>
  `,
  styles: `
    .page { max-width: 1100px; }
    .line { margin-top: var(--space-1); font-size: 18px; }
    .whose { margin-top: var(--space-2); }
    .urgent { border: 2px solid var(--urgent); display: grid; gap: var(--space-2); padding: var(--space-5); }
    .urgent h2 { font-size: 15px; scroll-margin-top: calc(84px + var(--demo-line, 0px)); }
    .urgent h2:focus-visible { outline: none; }
    li { padding: var(--space-4) 0; }
    .week { text-align: center; }
    .write, .caught { display: grid; gap: var(--space-3); }
    .task { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-1) var(--space-3); padding-top: var(--space-3); border-top: 1px solid var(--border); }
    @media (max-width: 599px) { .urgent { padding: var(--space-4); } }
  `,
})
export class TodayPage {
  private readonly api = inject(Api);
  protected readonly account = inject(AccountService);
  private readonly toasts = inject(ToastService);
  protected readonly service = inject(TodayService);
  protected readonly welcome = inject(WelcomeService);
  protected readonly tasks = inject(TaskFormService);
  protected readonly Math = Math;
  protected readonly step = PAGE;
  protected readonly maxTake = MAX_TAKE;

  protected readonly page = live(
    () => `today ${this.account.today()} ${this.service.take()} ${this.service.moreNew()}`,
    () => this.api.today({ take: this.service.take(), moreNewContacts: this.service.moreNew() }),
  );
  protected readonly busy = signal(false);
  /** Acted on: off the screen at once, before the server's new list is here. */
  private readonly gone = signal<ReadonlySet<string>>(new Set());
  /** Taken back with "Undo": it gets the focus once it is on the list again. */
  private readonly back = signal<string | null>(null);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  protected readonly items = computed(() => this.page.data()?.items.filter((i) => !this.gone().has(i.id)));

  constructor() {
    effect(() => {
      const data = this.page.data();
      if (!data) return;
      this.service.count.set(data.total);
      this.gone.set(new Set());
      const back = untracked(this.back);
      if (!back || !data.items.some((i) => i.id === back)) return;
      this.back.set(null);
      // "Undo" went away with its message. Somewhere else already: the keyboard stays there.
      this.afterDrawing(() => { if (document.activeElement === document.body) this.itemViews().find((i) => i.dataset['item'] === back)?.focus(); });
    });
  }

  protected readonly choosing = signal(false);
  /** "Mine" or "Everybody": the server remembers it, and the number in the menu follows. */
  protected async show(everybody: boolean): Promise<void> {
    if (!!this.page.data()?.showsEverybody === everybody || this.choosing()) return;
    this.choosing.set(true);
    try {
      await this.api.chooseTodayView(everybody);
    } catch (error) {
      this.toasts.failed(error);
    } finally {
      this.choosing.set(false);
    }
  }
  protected visible = (fresh: NewContacts): NewContacts =>
    this.gone().size ? { ...fresh, companies: fresh.companies.filter((c) => !this.gone().has(c.id)) } : fresh;

  protected done(item: TodayItem, reason: TodayReason): Promise<void> {
    const id = reason.taskId!;
    return this.act(item.id, () => this.api.completeTask(id), 'Done.', () => this.api.reopenTask(id));
  }

  protected snooze(item: TodayItem, days: number): Promise<void> {
    const untilOn = addDays(this.account.today(), days);
    const text = `Back on ${dueLabel(untilOn, this.account.today()).text.replace('Tomorrow', 'your list tomorrow')}.`;
    const tasks = item.reasons.filter((r) => r.taskId).map((r) => ({ id: r.taskId!, dueOn: r.taskDueOn }));
    if (!item.company && !item.person) {
      return this.act(item.id, () => this.api.rescheduleTask(item.id, untilOn), text, () => this.api.rescheduleTask(item.id, tasks[0].dueOn));
    }

    const subject = item.company ? { companyId: item.company.id } : { personId: item.person!.id };
    return this.act(
      item.id,
      () => this.api.snooze({ ...subject, reason: item.reasons[0].reason, untilOn, taskIds: tasks.map((t) => t.id) }),
      text,
      () => this.api.endSnooze({ ...subject, tasks }),
    );
  }

  /** "Let it go": Not interested, which keeps them and their history. */
  protected letGo(item: TodayItem): Promise<void> {
    const [kind, record] = item.company ? (['companies', item.company] as const) : (['people', item.person!] as const);
    return this.act(item.id, () => this.api.setStatus(kind, record.id, NOT_INTERESTED), `${item.name} is marked Not interested.`, () =>
      this.api.setStatus(kind, record.id, record.status));
  }

  /** Their message needs no answer. Nothing is sent, and whatever else there is about them stays. */
  protected async noReply(item: TodayItem): Promise<void> {
    if (this.busy()) return;
    const subject = item.company ? { companyId: item.company.id } : { personId: item.person!.id };
    const at = this.items()!.findIndex((i) => i.id === item.id);
    const more = { label: 'Add a task', run: () => this.tasks.open(item.company, item.person) };
    this.busy.set(true);
    this.gone.update((all) => new Set([...all, item.id]));
    // What was pressed is gone: the keyboard goes on from the item that took its place.
    this.afterDrawing(() => (this.itemViews().at(Math.min(at, this.itemViews().length - 1)) ?? document.getElementById('main'))?.focus());
    try {
      const { doneUtc } = await this.api.noReplyNeeded({ ...subject, messageId: item.reasons[0].lastMessageId! });
      if (doneUtc) this.toasts.show(`${item.name}: no reply needed.`, { label: 'Undo', run: () => void this.replyNeeded(item.id, { ...subject, doneUtc }) }, { more });
      else this.toasts.show(`${item.name}: this was already taken care of.`, undefined, { more });
    } catch (error) {
      this.gone.update((all) => new Set([...all].filter((x) => x !== item.id)));
      this.toasts.failed(error);
    } finally {
      this.busy.set(false);
    }
  }

  private async replyNeeded(id: string, what: Parameters<Api['undoNoReplyNeeded']>[0]): Promise<void> {
    this.back.set(id);
    try {
      await this.api.undoNoReplyNeeded(what);
    } catch (error) {
      this.back.set(null);
      this.toasts.failed(error);
    }
  }

  private itemViews = (): HTMLElement[] => [...this.host.nativeElement.querySelectorAll<HTMLElement>('bd-today-item')];
  private afterDrawing = (work: () => void): void => void afterNextRender(work, { injector: this.injector });

  protected notFit(_: NewContacts, company: Company): Promise<void> {
    return this.act(company.id, () => this.api.setStatus('companies', company.id, NOT_INTERESTED), `${company.name} is marked Not interested.`, () =>
      this.api.setStatus('companies', company.id, company.status));
  }

  protected skip(company: Company): Promise<void> {
    return this.act(company.id, async () => {
      await this.api.skipNewContact(company.id);
    }, `${company.name} is skipped for now.`, () => this.api.endSnooze({ companyId: company.id }));
  }

  /** Five more than were already contacted today, whatever the daily number is. */
  protected showMoreNew(fresh: NewContacts): void {
    this.service.moreNew.set(Math.min(MAX_MORE_NEW, Math.max(0, fresh.madeToday - fresh.daily) + 5));
  }

  private async act(id: string, action: () => Promise<unknown>, text: string, undo: () => Promise<unknown>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.gone.update((all) => new Set([...all, id]));
    try {
      await action();
      this.toasts.show(text, { label: 'Undo', run: () => void undo().catch((error: unknown) => this.toasts.failed(error)) });
    } catch (error) {
      this.gone.update((all) => new Set([...all].filter((x) => x !== id)));
      this.toasts.failed(error);
    } finally {
      this.busy.set(false);
    }
  }
}
