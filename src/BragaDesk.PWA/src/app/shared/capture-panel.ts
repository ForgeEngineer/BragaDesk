import { Component, ElementRef, Injector, afterNextRender, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { AiService } from '../core/ai.service';
import { Api } from '../core/api';
import { CaptureForm, DealForm, KEEP, Who, dealToChange, fieldOf, isTicked, offerValue, tickValue, toForm, toInput } from '../core/capture';
import { CaptureService } from '../core/capture.service';
import { dayHeading, formatDate } from '../core/dates';
import { FormState } from '../core/form-state';
import { ACTIVITY_LABELS, ActivityType, CaptureInput, Contact, ContactState, DEAL_STAGES, Direction, OpenDeal, Stage, labelOf } from '../core/models';
import { formatMoney, parseMoney } from '../core/money';
import { toProblem } from '../core/problem';
import { SavedService } from '../core/saved.service';
import { AiOff } from './ai-off';
import { Modal } from './modal';
import { Found, RecordPicker } from './record-picker';

/** The box itself: on Today, and in the dialog that opens from the header. */
@Component({
  selector: 'bd-capture-box',
  imports: [AiOff, FormsModule],
  template: `
    <form class="bd-stack bd-stack--tight" (ngSubmit)="capture.read(onToday() ? null : capture.about())" novalidate>
      <label class="bd-field"><span [class.big]="onToday()">{{ onToday() ? 'What happened?' : 'In your own words' }}</span>
        <textarea class="bd-input" name="text" [rows]="onToday() ? 2 : 5" [attr.maxlength]="max()" [readOnly]="capture.busy()" [attr.aria-invalid]="!!error()" aria-describedby="capture-help"
          placeholder="Talked to Mike, wants a quote by Friday" [(ngModel)]="capture.text" (keydown.control.enter)="capture.read(onToday() ? null : capture.about())"></textarea></label>
      @if (error(); as message) { <p class="bd-error bd-break" role="alert">{{ message }}</p> }
      @if (ai.examples().length) {
        <div class="examples" role="group" aria-label="Prepared examples">
          <p class="bd-small"><strong>Demo: try a prepared example</strong></p>
          @for (e of ai.examples(); track e) { <button type="button" class="bd-btn" [disabled]="capture.busy()" (click)="capture.tryExample(e)">{{ e }}</button> }
        </div>
      }
      <div class="row" [class.bd-dialog__foot]="!onToday()">
        <div class="help">
          <p class="bd-muted bd-small" id="capture-help">Write down a call, email or visit. You'll find it in Activity.{{ ai.offBecause() ? '' : ' You check everything before it is saved.' }}</p>
          @if (ai.offBecause(); as why) { <bd-ai-off [why]="why" /> } @else if (ai.warning(); as text) { <p class="bd-muted bd-small">{{ text }}</p> }
        </div>
        <button type="submit" class="bd-btn bd-btn--main" [disabled]="capture.busy()">{{ capture.busy() ? 'Reading…' : 'Continue' }}</button>
      </div>
    </form>
  `,
  styles: `
    .big { font-size: 18px !important; font-weight: 700 !important; }
    textarea { min-height: 64px; }
    .row { display: flex; align-items: center; justify-content: space-between; gap: var(--space-3); }
    .help { min-width: 0; }
    .examples { display: grid; gap: var(--space-2); }
    .examples .bd-btn { justify-content: flex-start; padding-block: var(--space-2); text-align: left; white-space: normal; font-weight: 500; }
    @media (max-width: 599px) { .row { flex-wrap: wrap; justify-content: flex-end; } .help { flex: 1 1 100%; } }
  `,
})
export class CaptureBox {
  protected readonly capture = inject(CaptureService);
  protected readonly ai = inject(AiService);
  private readonly account = inject(AccountService);
  readonly onToday = input(false);
  protected readonly max = computed(() => this.account.settings()?.limits.captureTextMaxLength ?? null);
  /** Said once: by the dialog while it is open. */
  protected readonly error = computed(() => (this.onToday() === (this.capture.step() === 'closed') ? this.capture.error() : ''));
}

const TYPES = [ActivityType.Call, ActivityType.Email, ActivityType.LinkedIn, ActivityType.Meeting, ActivityType.Note].map((value) => ({ value, label: value === ActivityType.LinkedIn ? 'LinkedIn' : ACTIVITY_LABELS[value] }));

/** "Is this right?" Every part can be changed or left out. Nothing was saved before "Looks right". */
@Component({
  selector: 'bd-capture-review',
  imports: [FormsModule, RecordPicker],
  template: `
    <form class="bd-stack" (ngSubmit)="save()" novalidate>
      @if (ai.examples().length) { <p class="bd-small"><span class="bd-chip">Prepared example</span> In the real app the AI reads your own words like this.</p> }
      <fieldset class="part">
        <legend>Who</legend>
        @if (contact.mentions; as name) { <p class="ask bd-small bd-break">Your text also names {{ name }}. Check that this is the right contact.</p> }
        @if (!choosing()) {
          <div class="row"><strong class="bd-break">{{ nameOf(known()!) }}</strong><button type="button" class="bd-btn" aria-label="Change who this is about" (click)="choosing.set(true)">Change</button></div>
        } @else {
          @if (contact.state === states.Choose) { <p class="ask">More than one contact fits. Which one?</p> }
          @if (contact.state === states.Missing) { <p class="ask">Your text doesn't say who. Who is it about?</p> }
          @if (contact.state === states.New) { <p class="bd-small bd-break">Not on your list yet, so this adds them.</p> }
          <div role="radiogroup" aria-label="Who this is about" class="options">
            @for (o of options; track $index) {
              <label class="bd-check bd-break"><input type="radio" name="who" [value]="'' + $index" [checked]="choice() === '' + $index" (change)="choose('' + $index)" /> {{ nameOf(o) }}</label>
            }
            <label class="bd-check"><input type="radio" name="who" value="new" [checked]="choice() === 'new'" (change)="choose('new')" /> Someone new</label>
            <label class="bd-check"><input type="radio" name="who" value="other" [checked]="choice() === 'other'" (change)="choose('other')" /> {{ options.length ? 'Someone else on my list' : 'Someone on my list' }}</label>
          </div>
          @if (choice() === 'new') {
            <div class="bd-form-grid">
              <label class="bd-field"><span>Person</span><input class="bd-input" name="newPerson" autocomplete="off" [attr.aria-invalid]="!!errors()['contact.newPersonName']" [(ngModel)]="newPerson" />
                @if (errors()['contact.newPersonName']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              @if (inCompany && joins()) {
                <div class="bd-field"><span>Company</span><div class="row"><strong class="bd-break">{{ inCompany.companyName }}</strong><button type="button" class="bd-btn" (click)="joins.set(false)">Change company</button></div></div>
              } @else {
                <label class="bd-field"><span>Company</span><input class="bd-input" name="newCompany" autocomplete="off" [attr.aria-invalid]="!!errors()['contact.newCompanyName']" [(ngModel)]="newCompany" />
                  <span class="bd-muted bd-small">Added as a new company. Leave it empty if there is none.</span>
                  @if (errors()['contact.newCompanyName']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              }
            </div>
          }
          @if (choice() === 'other') {
            @if (other(); as o) { <div class="row"><strong class="bd-break">{{ nameOf(o) }}</strong><button type="button" class="bd-btn" (click)="pick(null)">Remove</button></div> }
            @else {
              <div class="bd-form-grid">
                <bd-record-picker kind="people" label="Find a person" (picked)="pick($event, true)" />
                <bd-record-picker kind="companies" label="Or a company" (picked)="pick($event, false)" />
              </div>
            }
          }
        }
        @if (errors()['who']; as m) { <p class="bd-error">{{ m }}</p> }
        @if (known()?.doNotContact) { <p class="bd-urgent bd-small">Marked Do not contact: only what they told you can be logged.</p> }
      </fieldset>

      <fieldset class="part">
        <legend class="sr-only">Activity</legend>
        <div class="row"><label class="bd-check bd-break"><input type="checkbox" name="activityOn" [(ngModel)]="form.activity.on" /> <span>Log what happened<span class="line">{{ activityLine() }}</span></span></label>
          @if (form.activity.on && !isOpen('activity')) { <button type="button" class="bd-btn" aria-label="Edit what happened" (click)="openPart('activity')">Edit</button> }</div>
        @if (form.activity.on && !isOpen('activity')) { <p class="words bd-small bd-break">{{ form.activity.summary }}</p> }
        @if (form.activity.on) {
          <div class="bd-choice" role="group" aria-label="What kind">
            @for (t of types; track t.value) { <button type="button" class="bd-btn" [attr.aria-pressed]="form.activity.type === t.value" (click)="form.activity.type = t.value">{{ t.label }}</button> }
          </div>
          <div class="bd-choice" role="group" aria-label="Who contacted whom">
            @for (d of directions; track d.value) { <button type="button" class="bd-btn" [attr.aria-pressed]="form.activity.type !== note && form.activity.direction === d.value" (click)="setDirection(d.value)">{{ d.label }}</button> }
          </div>
        }
        @if (form.activity.on && isOpen('activity')) {
          <div class="bd-form-grid">
            <label class="bd-field"><span>Day</span><input class="bd-input" type="date" name="occurredOn" [max]="account.today()" [attr.aria-invalid]="!!errors()['activity.occurredOn']" [(ngModel)]="form.activity.occurredOn" />
              @if (form.activity.words && !form.activity.occurredOn) { <span class="ask bd-small bd-break">You wrote “{{ form.activity.words }}”. Which day was it?</span> }
              @if (errors()['activity.occurredOn']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          </div>
          <label class="bd-field"><span>Your words</span><textarea class="bd-input" name="summary" rows="3" [attr.aria-invalid]="!!errors()['activity.summary']" [(ngModel)]="form.activity.summary"></textarea>
            @if (errors()['activity.summary']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        }
      </fieldset>

      @for (task of form.tasks; track $index; let i = $index) {
        <fieldset class="part">
          <legend class="sr-only">Task {{ i + 1 }}</legend>
          <div class="row"><label class="bd-check bd-break"><input type="checkbox" [name]="'taskOn' + i" [(ngModel)]="task.on" /> <span>Add a task<span class="line">{{ task.title }}{{ task.dueOn ? ', due ' + date(task.dueOn) : '' }}</span></span></label>
            @if (task.on && !isOpen('tasks.' + i)) { <button type="button" class="bd-btn" [attr.aria-label]="'Edit task: ' + task.title" (click)="openPart('tasks.' + i)">Edit</button> }</div>
          @if (task.on && isOpen('tasks.' + i)) {
            <div class="bd-form-grid">
              <label class="bd-field"><span>What to do</span><input class="bd-input" [name]="'taskTitle' + i" [attr.aria-invalid]="!!errors()['tasks.' + i + '.title']" [(ngModel)]="task.title" />
                @if (errors()['tasks.' + i + '.title']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              <label class="bd-field"><span>Due</span><input class="bd-input" type="date" [name]="'taskDue' + i" [(ngModel)]="task.dueOn" />
                @if (task.words && !task.dueOn) { <span class="ask bd-small bd-break">You wrote “{{ task.words }}”. Which day? Empty means no date.</span> }</label>
            </div>
          }
          @if (task.on && account.isTeam() && (named || isOpen('tasks.' + i))) {
            <label class="bd-field"><span>Who does it</span>
              @if (named) { <span class="ask bd-small bd-break">Your text names {{ named }}, so please choose.</span> }
              <select class="bd-input" [name]="'taskWho' + i" [attr.aria-invalid]="!!errors()['tasks.' + i + '.assignedToUserId']" [ngModel]="task.who ?? account.me()!.userId" (ngModelChange)="task.who = $event">
                @if (task.who === '') { <option value="">Choose one</option> }
                @for (t of account.team(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }
              </select>
              @if (errors()['tasks.' + i + '.assignedToUserId']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          }
        </fieldset>
      }

      @if (form.deal; as deal) {
        @if (deal.proposed || deal.on) {
        <fieldset class="part">
          <legend class="sr-only">Deal</legend>
          <div class="row"><label class="bd-check bd-break"><input type="checkbox" name="dealOn" [(ngModel)]="deal.on" /> <span>{{ deal.id === 'new' ? 'Add a deal' : 'Change a deal' }}<span class="line">{{ dealLine() }}</span></span></label>
            @if (deal.on && !isOpen('deal')) { <button type="button" class="bd-btn" aria-label="Edit deal" (click)="openPart('deal')">Edit</button> }</div>
          @if (deal.on && isOpen('deal')) {
            <div class="bd-form-grid">
              @if (openDeals().length) {
                <label class="bd-field bd-wide"><span>Which deal</span>
                  <select class="bd-input" name="dealId" [attr.aria-invalid]="!!errors()['deal.id']" [ngModel]="deal.id" (ngModelChange)="chooseDeal(deal, $event)">
                    @if (!deal.id) { <option value="">Choose one</option> }
                    @for (d of openDeals(); track d.id) { <option [value]="d.id">{{ d.title }}{{ d.value === null ? '' : ', now ' + money(d.value) }}</option> }
                    <option value="new">A new deal</option>
                  </select>
                  @if (errors()['deal.id']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              }
              @if (deal.id === 'new') {
                <label class="bd-field bd-wide"><span>What it is about</span><input class="bd-input" name="dealTitle" [attr.aria-invalid]="!!errors()['deal.title']" [(ngModel)]="deal.title" />
                  @if (errors()['deal.title']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              }
              <label class="bd-field"><span>Value in dollars</span><input class="bd-input" name="dealValue" inputmode="decimal" autocomplete="off" [attr.aria-invalid]="!!errors()['deal.value']" [ngModel]="deal.value" (ngModelChange)="deal.value = $event; deal.typed = true" />
                @if (deal.valueWords && !deal.value) { <span class="ask bd-small bd-break">You wrote “{{ deal.valueWords }}”. How much is it?</span> }
                @else if (!deal.value) { <span class="bd-muted bd-small">{{ deal.id === 'new' ? 'You gave no amount.' : 'Empty: stays as it is.' }}</span> }
                @if (deal.current !== null) { <span class="bd-muted bd-small">Now {{ money(deal.current) }}.</span> }
                @if (errors()['deal.value']; as m) { <span class="bd-error">{{ m }}</span> }</label>
              <label class="bd-field"><span>Stage</span><select class="bd-input" name="dealStage" [(ngModel)]="deal.stage"><option [ngValue]="0">{{ deal.id === 'new' ? 'New' : 'Stays as it is' }}</option>
                @for (s of stages; track s.value) { @if (deal.id !== 'new' || s.value !== newStage) { <option [ngValue]="s.value">{{ s.label }}</option> } }</select></label>
              @if (deal.expiresOn || deal.words) {
                <label class="bd-field"><span>Quote expires</span><input class="bd-input" type="date" name="dealExpires" [(ngModel)]="deal.expiresOn" />
                  @if (deal.words && !deal.expiresOn) { <span class="ask bd-small bd-break">You wrote “{{ deal.words }}”. Which day? Empty means no date.</span> }</label>
              }
            </div>
          }
        </fieldset>
        }
        @if (deal.offered !== null && !checkingDeals()) {
          <fieldset class="part">
            <legend class="sr-only">Deal value</legend>
            <label class="bd-check bd-break"><input type="checkbox" name="valueOn" [ngModel]="isTicked(deal)" (ngModelChange)="tick(deal, $event)" />
              <span>{{ isAsked ? 'Is ' + money(deal.offered) + ' the deal value?' : 'Change the deal value' }}
                @if (deal.current !== null) { <span class="line">{{ money(deal.current) }} → {{ money(deal.offered) }}</span> }</span></label>
          </fieldset>
        }
      }

      @for (f of contactFields; track f.name) {
        @if (form[f.name]; as field) {
          <fieldset class="part">
            <legend class="sr-only">{{ f.label }}</legend>
            <div class="row"><label class="bd-check bd-break"><input type="checkbox" [name]="f.name + 'On'" [(ngModel)]="field.on" /> <span>Save this {{ f.label.toLowerCase() }}<span class="line">{{ field.value }}</span></span></label>
              @if (field.on && !isOpen(f.name)) { <button type="button" class="bd-btn" [attr.aria-label]="'Edit ' + f.label.toLowerCase()" (click)="openPart(f.name)">Edit</button> }</div>
            @if (field.on && isOpen(f.name)) {
              <label class="bd-field"><span>{{ f.label }}</span><input class="bd-input" [name]="f.name" autocomplete="off" [attr.aria-invalid]="!!errors()[f.name]" [(ngModel)]="field.value" />
                <span class="bd-muted bd-small bd-break">Replaces the one there is now, if any.</span>
                @if (errors()[f.name]; as m) { <span class="bd-error">{{ m }}</span> }</label>
            }
          </fieldset>
        }
      }

      @if (named && form.inCharge) {
        <fieldset class="part">
          <legend class="sr-only">In charge</legend>
          <label class="bd-field"><span>Who is in charge of them</span>
            <select class="bd-input" name="inCharge" [attr.aria-invalid]="!!errors()['inCharge']" [(ngModel)]="form.inCharge">
              <option [value]="keep">Leave it as it is</option>
              @for (t of account.team(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }
              <option value="nobody">Nobody</option>
            </select>
            @if (errors()['inCharge']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        </fieldset>
      }
      @if (form.optOut; as stop) {
        <fieldset class="part">
          <legend class="sr-only">Do not contact</legend>
          <label class="bd-check"><input type="checkbox" name="optOut" [(ngModel)]="stop.on" /> Asked not to be contacted</label>
          @if (stop.on) {
            @if (alsoCompany(); as name) { <label class="bd-check bd-break"><input type="checkbox" name="wholeCompany" [(ngModel)]="stop.wholeCompany" /> Nobody else at {{ name }} either</label> }
            <p class="bd-muted bd-small">Marks them Do not contact and closes their follow-up reminders.</p>
          }
        </fieldset>
      }

      <div class="bd-dialog__foot">
        @if (problem(); as message) { <p class="bd-error bd-break" role="alert">{{ message }}</p> }
        <div class="foot">
          <button type="button" class="bd-btn" (click)="capture.back()">Change my text</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="state.busy() || checkingDeals()">{{ state.busy() ? 'Saving…' : 'Looks right' }}</button>
        </div>
      </div>
    </form>
  `,
  styles: `
    .part { display: grid; gap: var(--space-2); min-width: 0; margin: 0; padding: var(--space-3); border: 1px solid var(--border); border-radius: var(--radius-control); }
    legend { padding: 0 var(--space-1); font-size: 14px; font-weight: 600; }
    .row { display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); min-height: var(--tap); }
    .line { display: block; font-weight: 500; }
    .row input { flex: none; }
    .words { display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 3; line-clamp: 3; overflow: hidden; color: var(--muted); }
    .options { display: grid; }
    .ask { padding: var(--space-1) var(--space-2); border-left: 3px solid var(--accent); font-weight: 600; }
    .foot { display: flex; flex-wrap: wrap; gap: var(--space-2); }
    .foot .bd-btn--main { flex: 1; }
  `,
})
export class CaptureReview {
  private readonly api = inject(Api);
  private readonly savedTo = inject(SavedService);
  protected readonly account = inject(AccountService);
  protected readonly capture = inject(CaptureService);
  protected readonly ai = inject(AiService);
  protected readonly state = new FormState();

  private readonly proposal = this.capture.proposal()!;
  protected readonly contact = this.proposal.contact!;
  protected readonly form: CaptureForm = toForm(this.proposal, this.capture.text().trim(), this.account.today());
  /** The teammates the text names: then the user says who does what. "Ana and Pat" */
  protected readonly named = new Intl.ListFormat('en-US').format((this.proposal.teammates ?? []).flatMap((id) => this.account.nameOf(id) ?? []));
  protected readonly keep = KEEP;
  protected readonly inCompany = this.contact.newInCompany;
  /** The company alone is a choice too, when the person was not found there. */
  protected readonly options: Contact[] = [...this.contact.options, ...(this.inCompany ? [this.inCompany] : [])];

  protected readonly choice = signal(this.contact.state === ContactState.Found ? '0' : this.contact.state === ContactState.New ? 'new' : '');
  protected readonly choosing = signal(this.contact.state !== ContactState.Found);
  protected readonly newPerson = signal(this.contact.newPersonName ?? '');
  protected readonly newCompany = signal(this.contact.newCompanyName ?? '');
  protected readonly joins = signal(!!this.inCompany);
  protected readonly other = signal<Contact | null>(null);
  protected readonly openDeals = signal<OpenDeal[]>([]);
  /** Until their open deals are here, saving could add a deal that exists already. */
  protected readonly checkingDeals = signal(!!this.form.deal);
  private dealsRun = 0;
  /** Parts shown with their fields: what the user opened, and whatever has a question or a mistake. */
  private readonly open = signal<ReadonlySet<string>>(new Set([
    ...(this.form.activity.words ? ['activity'] : []),
    ...this.form.tasks.flatMap((t, i) => (t.words ? [`tasks.${i}`] : [])),
    ...(this.form.deal?.valueWords || this.form.deal?.words ? ['deal'] : []),
  ]));
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected readonly known = computed(() => (this.choice() === 'other' ? this.other() : (this.options[Number(this.choice() || NaN)] ?? null)));
  private readonly who = computed<Who>(() => {
    const known = this.known();
    if (known) return { known };
    return this.choice() === 'new' ? { newPerson: this.newPerson(), newCompany: this.newCompany(), inCompany: this.joins() ? this.inCompany : null } : null;
  });
  protected readonly alsoCompany = computed(() => {
    const who = this.who();
    if (!who) return null;
    if ('known' in who) return who.known.personId ? who.known.companyName : null;
    return who.newPerson.trim() ? (who.inCompany?.companyName ?? (who.newCompany.trim() || null)) : null;
  });

  protected readonly states = ContactState;
  protected readonly types = TYPES;
  protected readonly directions = [{ value: Direction.Outbound, label: 'I contacted them' }, { value: Direction.Inbound, label: 'They contacted me' }];
  protected readonly note = ActivityType.Note;
  /** Nobody said the amount is the deal's value. */
  protected readonly isAsked = this.proposal.reading!.askValue !== null;
  protected readonly isTicked = isTicked;
  protected readonly stages = DEAL_STAGES;
  protected readonly newStage = Stage.New;
  protected readonly contactFields = [{ name: 'phone', label: 'Phone' }, { name: 'email', label: 'Email' }] as const;
  protected money = formatMoney;
  protected readonly errors = this.state.errors;
  /** A problem of the whole, or the first of a field, so it is seen however far the form is scrolled. */
  protected readonly problem = computed(() => this.state.error() || Object.values(this.errors())[0] || '');

  constructor() {
    effect(() => {
      const known = this.known();
      untracked(() => void this.loadDeals(known));
    });
  }

  protected nameOf = (c: Contact): string => [c.personName, c.companyName].filter(Boolean).join(' · ') + (c.doNotContact ? ' (Do not contact)' : '');

  protected isOpen = (part: string): boolean => this.open().has(part);
  protected date = (day: string): string => formatDate(day, this.account.today());

  /** The button is gone then: the keyboard goes on in the first field. */
  protected openPart(part: string): void {
    this.open.update((all) => new Set([...all, part]));
    const fields = { activity: 'occurredOn', deal: 'dealTitle' }[part] ?? (part.startsWith('tasks.') ? `taskTitle${part.slice(6)}` : part);
    afterNextRender(() => {
      const find = (name: string) => this.host.nativeElement.querySelector<HTMLElement>(`[name="${name}"]`);
      ((part === 'deal' && find('dealId')) || find(fields))?.focus();
    }, { injector: this.injector });
  }

  /** One tap: who contacted whom also makes a contact out of a note. */
  protected setDirection(direction: Direction): void {
    const { activity } = this.form;
    activity.direction = direction;
    if (activity.type === ActivityType.Note) activity.type = ActivityType.Call;
  }

  protected chooseDeal(deal: DealForm, id: string): void {
    deal.id = id;
    offerValue(deal, this.proposal.reading!, this.openDeals().find((d) => d.id === id)?.value ?? null);
  }

  protected tick(deal: DealForm, on: boolean): void {
    tickValue(deal, on);
    if (on && ((deal.id === 'new' && !deal.title.trim()) || !deal.id)) this.open.update((all) => new Set([...all, 'deal']));
  }

  protected activityLine(): string {
    const { type, direction, occurredOn } = this.form.activity;
    const who = type === ActivityType.Note || type === ActivityType.Meeting ? '' : direction === Direction.Inbound ? 'they contacted me' : 'I contacted them';
    return [ACTIVITY_LABELS[type], who, occurredOn && dayHeading(occurredOn, this.account.today()).replace(/^(To|Yester)day$/, (day) => day.toLowerCase())].filter(Boolean).join(', ');
  }

  protected dealLine(): string {
    const deal = this.form.deal!;
    const open = this.openDeals(); // always read: `deal.id` changes when they arrive
    const title = deal.id === 'new' ? deal.title : (open.find((d) => d.id === deal.id)?.title ?? 'Which one?');
    const value = parseMoney(deal.value);
    const amount = value === null || value === undefined ? '' : (deal.current !== null && deal.current !== value ? `${formatMoney(deal.current)} → ` : '') + formatMoney(value);
    return [title, amount, deal.stage ? labelOf(DEAL_STAGES, deal.stage) : '', deal.expiresOn && `quote expires ${this.date(deal.expiresOn)}`].filter(Boolean).join(', ');
  }

  private refuse(errors: Record<string, string>): void {
    const parts = Object.keys(errors).map((name) => (/^tasks\.\d+/.exec(name)?.[0] ?? name.split('.')[0]));
    this.open.update((all) => new Set([...all, ...parts]));
    this.state.refuse(errors);
  }

  protected choose(choice: string): void {
    this.choice.set(choice);
    this.errors.set({});
  }

  protected pick(found: Found | null, isPerson = false): void {
    this.other.set(found && {
      personId: isPerson ? found.id : null,
      companyId: isPerson ? (found.companyId ?? null) : found.id,
      personName: isPerson ? found.name : null,
      companyName: isPerson ? (found.companyName ?? null) : found.name,
      doNotContact: found.doNotContact,
    });
  }

  /** Which of the contact's open deals is meant is worked out here, or asked: never guessed. */
  private async loadDeals(contact: Contact | null): Promise<void> {
    const deal = this.form.deal;
    if (!deal) return;
    const mine = ++this.dealsRun;
    let open: OpenDeal[] = [];
    if (contact) {
      this.checkingDeals.set(true);
      try {
        open = await this.api.captureDeals({ ...(contact.companyId ? { companyId: contact.companyId } : {}), ...(contact.personId ? { personId: contact.personId } : {}) });
      } catch (error) {
        if (mine !== this.dealsRun) return;
        this.checkingDeals.set(false);
        this.state.error.set(`Their open deals couldn't be checked. ${toProblem(error).message}`);
        return;
      }
      if (mine !== this.dealsRun) return;
    }
    this.openDeals.set(open);
    // An amount alone is more likely about the deal they have than about a new one.
    this.chooseDeal(deal, dealToChange(this.proposal.reading!.deal ?? { isUpdate: true, title: '' }, open));
    this.checkingDeals.set(false);
    if (!deal.id) this.open.update((all) => new Set([...all, 'deal']));
  }

  protected async save(): Promise<void> {
    const { errors, input, rows } = toInput(this.form, this.who(), this.account.today());
    if (Object.keys(errors).length) return this.refuse(errors);
    let saved: Awaited<ReturnType<Api['confirmCapture']>> | null = null;
    await this.state.run(async () => (saved = await this.api.confirmCapture(input)));
    this.finish(saved, input, rows);
  }

  private finish(saved: Awaited<ReturnType<Api['confirmCapture']>> | null, input: CaptureInput, rows: readonly number[]): void {
    if (!saved) {
      const fields = Object.entries(this.errors()).map(([name, message]) => [fieldOf(name, rows), message]);
      if (fields.length) this.refuse(Object.fromEntries(fields));
      return;
    }
    const { id, ...changes } = input.deal ?? {}; // a deal alone only says what the activity is about
    const deal = input.deal && (id ? Object.keys(changes).length > 0 && `deal changed${input.deal.stage ? ` (${labelOf(DEAL_STAGES, input.deal.stage)})` : ''}` : 'deal added');
    const parts = [
      input.activity && `${ACTIVITY_LABELS[input.activity.type].toLowerCase()} logged`,
      rows.length ? (rows.length === 1 ? '1 task added' : `${rows.length} tasks added`) : '',
      deal,
      input.inCharge && 'person in charge changed',
      input.optOut && 'marked Do not contact',
    ].filter(Boolean);
    const what = parts.join(', ');
    const who = this.who();
    this.savedTo.show(
      {
        company: { id: saved.companyId, name: !who ? null : 'known' in who ? who.known.companyName : who.inCompany?.companyName ?? who.newCompany },
        person: { id: saved.personId, name: !who ? null : 'known' in who ? who.known.personName : who.newPerson },
        deal: { id: saved.dealId, name: this.openDeals().find((d) => d.id === saved.dealId)?.title ?? this.form.deal?.title },
      },
      what && `${what[0].toUpperCase()}${what.slice(1)}.`,
    );
    this.capture.saved();
  }
}

/** The dialog, which the shell hosts: first the box (when it was opened from the header), then the proposal. */
@Component({
  selector: 'bd-capture-panel',
  imports: [CaptureBox, CaptureReview, Modal],
  template: `
    @if (capture.step() !== 'closed') {
      <bd-modal [heading]="capture.step() === 'write' ? 'What happened?' : 'Is this right?'" [help]="capture.step() === 'write' ? 'what-happened' : 'check-capture'" (closed)="capture.close()"
        [loses]="capture.step() === 'write' ? 'Your text stays here for next time.' : 'Your text stays here for next time. What you changed in this window does not.'">
        @if (capture.step() === 'write') {
          @if (capture.about(); as c) {
            <div class="row"><p class="bd-break">With <strong>{{ c.personName ?? c.companyName }}</strong></p><button type="button" class="bd-btn" (click)="capture.about.set(null)">Someone else</button></div>
          }
          <bd-capture-box />
        } @else { <bd-capture-review /> }
      </bd-modal>
    }
  `,
  styles: `.row { display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); }`,
})
export class CapturePanel {
  protected readonly capture = inject(CaptureService);
}
