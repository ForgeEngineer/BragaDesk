import { Component, computed, effect, inject, linkedSignal, signal, untracked } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { dueLabel, fromLocalInput, toLocalInput } from '../core/dates';
import { LogService, LogSubject } from '../core/log.service';
import { ActivityInput, ActivityType, Company, Direction, Person } from '../core/models';
import { Problem, toProblem } from '../core/problem';
import { SavedService, SavedTo } from '../core/saved.service';
import { CompanyForm, PersonForm } from './forms';
import { Icon, IconName } from './icon';
import { Modal } from './modal';
import { Found, Picked, RecordPicker } from './record-picker';

const TYPES: { type: ActivityType; label: string; icon: IconName }[] = [
  { type: ActivityType.Call, label: 'Call', icon: 'phone' },
  { type: ActivityType.Email, label: 'Email', icon: 'mail' },
  { type: ActivityType.LinkedIn, label: 'LinkedIn', icon: 'linkedin' },
  { type: ActivityType.Meeting, label: 'Meeting', icon: 'meeting' },
  { type: ActivityType.Note, label: 'Note', icon: 'note' },
];

/** Things that happen all the time: one tap saves them. Only for "I contacted them". */
const QUICK: Partial<Record<ActivityType, string[]>> = {
  [ActivityType.Call]: ['Called, no answer', 'Called, left a message'],
  [ActivityType.Email]: ['Sent an email'],
  [ActivityType.LinkedIn]: ['Sent a LinkedIn message'],
};

/** What is saved when nothing else was written. */
const OPT_OUT = 'Asked not to be contacted';

/** "What happened?" Opened from anywhere through LogService; the shell hosts it once. */
@Component({
  selector: 'bd-log-panel',
  imports: [CompanyForm, FormsModule, Icon, Modal, NgTemplateOutlet, PersonForm, RecordPicker],
  template: `
    @if (log.subject(); as subject) {
      <bd-modal heading="What happened?" help="log" (closed)="log.close()" [loses]="subject.capture ? 'Your text stays here for next time.' : 'What you wrote in this window will be lost.'">
        <form class="bd-stack" (ngSubmit)="save(subject, summary())" novalidate>
          @if (subject.capture; as c) { <p class="bd-small" role="status">{{ c.note }} Here is the normal form, with your text in it.</p> <ng-container [ngTemplateOutlet]="words" /> }
          @if (subject.name) { <p class="bd-muted bd-break">With {{ subject.name }}</p> }
          @else {
            <div class="bd-form-grid">
              <bd-record-picker #people kind="people" label="Person" [invalid]="missingWho()" [(value)]="person" (picked)="pickPerson($event)" />
              <bd-record-picker #companies kind="companies" label="Company" [invalid]="missingWho()" [value]="company()" (valueChange)="pickCompany($event)" (picked)="companyBlocked.set($event.doNotContact)" />
            </div>
            <div class="new"><p class="bd-muted bd-small">Not on your list yet?</p>
              <button type="button" class="bd-btn" (click)="startAdding('person', people.search())"><bd-icon name="plus" [size]="18" /> Add a person</button>
              <button type="button" class="bd-btn" (click)="startAdding('company', companies.search())"><bd-icon name="plus" [size]="18" /> Add a company</button></div>
          }

          <div class="bd-stack bd-stack--tight"><p class="bd-small label" id="kind">What was it? <span class="bd-req">(required)</span></p>
          <div class="bd-choice" role="group" aria-labelledby="kind" [attr.aria-describedby]="missingType() ? 'kind-missing' : null">
            @for (t of types; track t.type) {
              <button type="button" class="bd-btn" [attr.aria-pressed]="type() === t.type" (click)="pickType(t.type)"><bd-icon [name]="t.icon" [size]="18" /> {{ t.label }}</button>
            }
          </div>
          @if (missingType()) { <p class="bd-error" id="kind-missing">Choose Note if you only want to write something down.</p> }</div>

          @if (type() && type() !== note) {
            <div class="bd-stack bd-stack--tight">
              <div class="bd-choice" role="group" aria-label="Who contacted whom">
                <button type="button" class="bd-btn" [disabled]="blocked()" [attr.aria-pressed]="direction() === out" (click)="direction.set(out)">I contacted them</button>
                <button type="button" class="bd-btn" [attr.aria-pressed]="direction() === inbound" (click)="direction.set(inbound)">They contacted me</button>
              </div>
              @if (blocked()) {
                <p class="bd-urgent bd-small">Marked Do not contact, so you can only log that they contacted you.</p>
              }
            </div>
          }

          @if (theyDid()) {
            <div class="bd-stack bd-stack--tight">
              <label class="bd-check"><input type="checkbox" name="optOut" [(ngModel)]="optOut" /> Asked not to be contacted</label>
              @if (optOut()) {
                @if (companyName(); as at) { @if (personId() || person()) {
                  <label class="bd-check bd-break"><input type="checkbox" name="wholeCompany" [(ngModel)]="wholeCompany" /> Nobody else at {{ at }} either</label>
                } }
                <p class="bd-muted bd-small">Marks them Do not contact and closes their follow-up reminders.</p>
              }
            </div>
          }

          @if (subject.companyId && subject.people.length) {
            <label class="bd-field"><span>Who</span>
              <select class="bd-input" name="who" [(ngModel)]="personId">
                <option value="">Nobody in particular</option>
                @for (p of subject.people; track p.id) { <option [value]="p.id">{{ p.name }}</option> }
              </select>
            </label>
          }

          @if (type() && showFollowUp()) {
            <div class="follow">
              <label class="bd-check"><input type="checkbox" name="followUp" [(ngModel)]="followUp" /> Remind me to follow up</label>
              @if (followUp()) {
                <input class="bd-input date" type="date" name="followUpOn" aria-label="Follow up on" [min]="account.today()" [(ngModel)]="followUpOn" />
              }
            </div>
          }

          @if (quick().length) {
            <div class="bd-stack bd-stack--tight">
              <p class="bd-small label" id="quick">Save with one tap</p>
              <div class="bd-choice" role="group" aria-labelledby="quick">
                @for (text of quick(); track text) {
                  <button type="button" class="bd-btn" [disabled]="saving()" (click)="save(subject, text)">{{ text }}</button>
                }
              </div>
            </div>
          }

          @if (!subject.capture) { <ng-container [ngTemplateOutlet]="words" /> }
          <ng-template #words>
          <label class="bd-field"><span>{{ quick().length ? 'Or write what happened' : 'What happened' }} @if (!optOut()) { <span class="bd-req">(required)</span> }</span>
            <textarea class="bd-input" name="summary" rows="3" [(ngModel)]="summary" [attr.aria-invalid]="!!error() && !missingWho() && !missingType()" placeholder="A few words are enough"></textarea>
          </label>
          </ng-template>

          @if (whenOpen()) {
            <label class="bd-field"><span>When</span>
              <input class="bd-input" type="datetime-local" name="when" [max]="nowLocal()" [(ngModel)]="when" />
            </label>
          } @else {
            <div class="when"><span>When: <strong>now</strong></span><button type="button" class="bd-btn bd-btn--quiet" (click)="whenOpen.set(true)">Change</button></div>
          }

          <div class="bd-dialog__foot">
            @if (error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
            <button type="submit" class="bd-btn bd-btn--main bd-btn--block" [disabled]="saving()">{{ saving() ? 'Saving…' : 'Save' }}</button>
          </div>
        </form>
      </bd-modal>
      @if (adding(); as what) {
        @if (what.kind === 'company') { <bd-company-form [startName]="what.name" (saved)="companyAdded($event)" (closed)="adding.set(null)" /> }
        @else { <bd-person-form [startName]="what.name" [startCompany]="company()" (saved)="personAdded($event)" (closed)="adding.set(null)" /> }
      }
    }
  `,
  styles: `
    .follow, .when { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2); }
    .new { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2); }
    .date { width: auto; }
    .label { font-weight: 600; }
  `,
})
export class LogPanel {
  protected readonly log = inject(LogService);
  protected readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly savedTo = inject(SavedService);

  protected readonly types = TYPES;
  protected readonly note = ActivityType.Note;
  protected readonly out = Direction.Outbound;
  protected readonly inbound = Direction.Inbound;

  protected readonly type = signal<ActivityType | null>(null);
  protected readonly missingType = signal(false);
  /** The form for somebody new, over this one. */
  protected readonly adding = signal<{ kind: 'company' | 'person'; name: string } | null>(null);
  protected readonly direction = signal<Direction>(Direction.Outbound);
  protected readonly personId = signal('');
  protected readonly summary = signal('');
  protected readonly when = signal('');
  protected readonly whenOpen = signal(false);
  protected readonly nowLocal = signal('');
  protected readonly followUpOn = signal('');
  protected readonly saving = signal(false);
  // Chosen here, when the panel does not know who it is about.
  protected readonly person = signal<Picked | null>(null);
  protected readonly company = signal<Picked | null>(null);
  protected readonly companyBlocked = signal(false);
  private readonly personBlocked = signal(false);
  protected readonly missingWho = signal(false);
  protected readonly companyName = computed(() => this.log.subject()?.companyName ?? this.company()?.name);
  protected readonly error = signal('');

  /** Do not contact: the subject itself, or the person picked. */
  protected readonly blocked = computed(() => {
    const subject = this.log.subject();
    if (subject && ((this.person() && this.personBlocked()) || (this.company() && this.companyBlocked()))) return true;
    return !!subject && (subject.doNotContact || subject.people.some((p) => p.id === this.personId() && p.doNotContact));
  });
  private readonly outbound = computed(() => !!this.type() && this.type() !== this.note && this.direction() === this.out);
  protected readonly theyDid = computed(() => !!this.type() && this.type() !== this.note && this.direction() === this.inbound);
  /** Only while "They contacted me" is chosen. */
  protected readonly optOut = linkedSignal({ source: this.theyDid, computation: () => false });
  protected readonly wholeCompany = signal(true);
  protected readonly showFollowUp = computed(() => !this.blocked() && !this.optOut());
  /** On by default when I contacted them, off otherwise; the user's own choice lasts until that changes. */
  protected readonly followUp = linkedSignal<boolean | null, boolean>({ source: () => (this.type() ? this.outbound() : null), computation: (out) => out ?? true });
  protected readonly quick = computed(() => (this.outbound() && !this.log.subject()?.capture ? QUICK[this.type()!] ?? [] : []));

  constructor() {
    effect(() => {
      const subject = this.log.subject();
      if (subject) untracked(() => this.reset(subject));
    });
    effect(() => {
      if (this.blocked()) this.direction.set(this.inbound);
    });
    effect(() => {
      const text = this.summary();
      untracked(() => this.log.subject()?.capture?.keep(text));
    });
  }

  protected pickType(type: ActivityType): void {
    this.type.set(type);
    this.missingType.set(false);
  }

  protected startAdding(kind: 'company' | 'person', typed: string): void {
    this.adding.set({ kind, name: typed.trim() });
  }

  protected companyAdded(company: Company): void {
    this.pickCompany({ id: company.id, name: company.name });
    this.companyBlocked.set(company.doNotContact);
    this.added();
  }

  protected personAdded(person: Person): void {
    this.pickPerson({ id: person.id, name: person.name, note: '', companyId: person.companyId, companyName: person.companyName, doNotContact: person.effectiveDoNotContact });
    this.person.set({ id: person.id, name: person.name });
    this.added();
  }

  private added(): void {
    this.adding.set(null);
    this.missingWho.set(false);
    this.error.set('');
  }

  protected pickPerson(found: Found): void {
    this.personBlocked.set(found.doNotContact);
    this.company.set(found.companyId ? { id: found.companyId, name: found.companyName ?? '' } : null);
    this.companyBlocked.set(false);
  }

  /** Another company, or none: the person belongs to the first one. */
  protected pickCompany(company: Picked | null): void {
    this.company.set(company);
    this.person.set(null);
  }

  private reset(subject: LogSubject): void {
    this.person.set(null);
    this.company.set(null);
    this.missingWho.set(false);
    const now = toLocalInput(new Date(), this.account.timeZone());
    this.type.set(subject.type);
    this.missingType.set(false);
    this.adding.set(null);
    this.direction.set(this.out);
    // Someone who is not in the list (a person's own page) stays the one it is about.
    this.personId.set(subject.personId && (!subject.people.length || subject.people.some((p) => p.id === subject.personId)) ? subject.personId : '');
    this.summary.set(subject.summary ?? '');
    this.optOut.set(false);
    this.wholeCompany.set(true);
    this.when.set(now);
    this.nowLocal.set(now);
    this.whenOpen.set(false);
    this.followUp.set(true);
    this.followUpOn.set(this.account.followUpOn());
    this.saving.set(false);
    this.error.set('');
  }

  protected async save(subject: LogSubject, summary: string): Promise<void> {
    if (this.saving()) return;
    const type = this.type();
    const occurredUtc = this.whenOpen() ? fromLocalInput(this.when(), this.account.timeZone()) : undefined;
    const optOut = this.optOut();
    if (optOut) summary = summary.trim() || OPT_OUT;
    const personId = this.personId() || this.person()?.id;
    const companyId = subject.companyId ?? this.company()?.id;
    this.missingWho.set(!personId && !companyId && !subject.dealId);
    if (this.missingWho()) return this.error.set('Choose the person or the company this is about.');
    this.missingType.set(!type);
    if (!type) return this.error.set('Pick what it was: Call, Email, LinkedIn, Meeting or Note.');
    if (!summary.trim()) return this.error.set('Write a few words about what happened.');
    if (occurredUtc === null) return this.error.set('Choose the day and time it happened.');
    const followUp = this.showFollowUp() && this.followUp();
    if (followUp && !this.followUpOn()) return this.error.set('Choose the day to follow up, or turn the reminder off.');

    const body: ActivityInput = {
      type,
      direction: type === this.note ? Direction.Internal : this.direction(),
      summary: summary.trim(),
      occurredUtc,
      companyId,
      personId: personId || undefined,
      dealId: subject.dealId,
      ...(this.outbound() && subject.usedObservation ? { usedObservation: subject.usedObservation } : {}),
    };

    const person = [this.person(), ...subject.people].find((p) => p?.id === personId);
    const to: SavedTo = {
      company: { id: companyId, name: this.companyName() },
      person: { id: personId, name: person?.name ?? subject.personName },
      deal: { id: subject.dealId, name: subject.dealTitle },
    };

    this.saving.set(true);
    this.error.set('');
    try {
      if (optOut) {
        const { direction: _, ...rest } = body;
        const { closedFollowUps: n } = await this.api.logOptOut({ ...rest, wholeCompany: !!body.personId && !!this.companyName() && this.wholeCompany() });
        this.savedTo.show(to, `Marked Do not contact${n ? `, and ${n === 1 ? '1 reminder' : `${n} reminders`} closed` : ''}.`);
      } else if (followUp) {
        const { followUp: task } = await this.api.logWithFollowUp({ ...body, followUpOn: this.followUpOn() });
        this.savedTo.show(to, `Follow-up: ${dueLabel(task.dueOn, this.account.today()).text}.`);
      } else {
        await this.api.logActivity(body);
        this.savedTo.show(to);
      }
      subject.capture?.saved();
      this.log.close();
    } catch (error) {
      const problem: Problem = toProblem(error);
      this.error.set(Object.values(problem.fields)[0] ?? problem.message);
    } finally {
      this.saving.set(false);
    }
  }
}
