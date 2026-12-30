import { Component, computed, inject, input, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { captureHere } from '../core/capture.service';
import { ConfirmService } from '../core/confirm.service';
import { ContactGuardService } from '../core/contact-guard.service';
import { distanceText } from '../core/distance';
import { EmailButtonService } from '../core/email-button.service';
import { ContactMethods, companyContact, httpUrl, shortUrl, mailHref, personContact, telHref } from '../core/links';
import { live } from '../core/live';
import { LogService } from '../core/log.service';
import { MessageService } from '../core/message.service';
import { ActivityType, Company, Person, SOURCES, labelOf } from '../core/models';
import { dependentsMessage, toProblem } from '../core/problem';
import { ToastService } from '../core/toast.service';
import { ProblemCard, Skeletons } from '../shared/bits';
import { ContactActions, Contacted } from '../shared/contact-actions';
import { CompanyForm, PersonForm } from '../shared/forms';
import { Hint, PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';
import { ObservationCard } from '../shared/observation-card';
import { DealsCard, HistoryCard, RecordLabels, TasksCard } from '../shared/record-cards';

export const PAGE_STYLES = `
  .back { display: inline-flex; align-items: center; gap: var(--space-1); min-height: var(--tap); font-weight: 600; text-decoration: none; justify-self: start; }
  .head { display: grid; gap: var(--space-3); }
  .title { display: flex; flex-wrap: wrap; align-items: flex-start; justify-content: space-between; gap: var(--space-2); }
  .title > div:first-child { flex: 1 1 240px; min-width: 0; }
  .columns { display: grid; gap: var(--space-4); align-items: start; }
  @media (min-width: 1100px) { .columns { grid-template-columns: minmax(0, 1.6fr) minmax(0, 1fr); } }
  /* One column: what to do first, then who they are, then what happened. */
  @media (max-width: 1099px) {
    .columns > .bd-stack { display: contents; }
    .columns bd-tasks-card { order: -1; }
    .columns bd-history-card { order: 1; }
  }
  dl { display: grid; gap: var(--space-1); }
  dl > div { display: grid; grid-template-columns: 80px minmax(0, 1fr); gap: var(--space-2); align-items: center; min-height: 32px; }
  dt { color: var(--muted); font-size: 14px; }
  dd a, .address { display: inline-block; padding: 10px 0; }
  .fails { display: block; color: var(--urgent); font-weight: 600; }
  .address { min-height: var(--tap); border: 0; background: none; color: var(--accent); text-align: left; text-decoration: underline; text-underline-offset: 3px; overflow-wrap: anywhere; }
  .person { display: grid; gap: var(--space-2); padding: var(--space-3) 0; }
  .person .who { display: flex; flex-wrap: wrap; align-items: center; gap: 0 var(--space-2); }
  .person .who a { display: inline-flex; align-items: center; min-height: var(--tap); font-weight: 700; color: var(--text); }
`;

@Component({
  selector: 'bd-company-page',
  imports: [CompanyForm, ContactActions, DealsCard, Hint, HistoryCard, Icon, ObservationCard, PageTitle, PersonForm, ProblemCard, RecordLabels, RouterLink, Skeletons, TasksCard],
  template: `
    @if (details.data(); as d) {
      @let c = d.company;
      <div class="bd-stack">
        <a class="back" routerLink="/companies"><bd-icon name="left" [size]="18" /> Companies</a>
        <section class="bd-card head" [attr.aria-label]="c.name">
          <div class="title">
            <div><bd-title help="company">{{ c.name }}</bd-title>@if (place(c); as text) { <p class="bd-muted bd-break">{{ text }}</p> }</div>
            <div class="bd-actions">
              <button type="button" class="bd-btn" (click)="editing.set(true)"><bd-icon name="edit" [size]="18" /> Edit</button>
              <button type="button" class="bd-btn" (click)="addingPerson.set(true)"><bd-icon name="plus" [size]="18" /> Add person</button>
              @if (account.isManager()) { <button type="button" class="bd-btn bd-btn--icon" aria-label="Delete company" (click)="remove(c)"><bd-icon name="trash" [size]="18" /></button> }
            </div>
          </div>
          <bd-record-labels kind="companies" [id]="c.id" [name]="c.name" [status]="c.status" [inCharge]="c.inChargeUserId" [tags]="c.tags" [doNotContact]="c.doNotContact" [ownDoNotContact]="c.doNotContact" />
          <div class="bd-actions">
            <button type="button" class="bd-btn bd-btn--main" (click)="log.forCompany(c, { people: members() })">What happened?</button>
            <bd-contact-actions [who]="{ companyId: c.id }" [methods]="contact(c)" [doNotContact]="c.doNotContact" (contacted)="contacted(c, $event)" (write)="messages.forCompany(c, { people: members(), personId: $event })" />
            @if (!c.doNotContact) { <button type="button" class="bd-btn" (click)="messages.forCompany(c, { people: members() })"><bd-icon name="edit" /> Write message</button> }
          </div>
        </section>

        <div class="columns">
          <div class="bd-stack">
            <bd-tasks-card [companyId]="c.id" />
            <bd-history-card [companyId]="c.id" [notesOnly]="true" />
            <bd-history-card [companyId]="c.id" />
          </div>
          <div class="bd-stack side">
            <section class="bd-card" aria-label="Contact details">
              <div class="bd-card__head"><h2>Contact details</h2></div>
              <dl>
                @if (c.primaryContact; as p) { <div><dt>Ask for</dt><dd class="bd-break"><a [routerLink]="['/people', p.id]">{{ p.name }}</a></dd></div> }
                @if (c.phone; as v) { <div><dt>Phone</dt><dd class="bd-break">@if (c.doNotContact) { {{ v }} } @else { <a [href]="tel(v)" (click)="guard.follow($event, { companyId: c.id }, callDone(c))">{{ v }}</a> }</dd></div> }
                @if (c.email; as v) { <div><dt>Email</dt><dd class="bd-break">@if (c.doNotContact) { {{ v }} } @else { <button type="button" class="address" (click)="writeTo(c, v)">{{ v }}</button> }@if (c.emailFails) { <span class="fails bd-small">This address doesn't work</span> }</dd></div> }
                @if (c.website; as v) { <div><dt>Website</dt><dd class="bd-break">@if (web(v); as href) { <a [href]="href" target="_blank" rel="noopener noreferrer">{{ short(v) }}</a> } @else { {{ v }} }</dd></div> }
                @if (c.city || c.state || c.zipCode) { <div><dt>{{ c.city || c.state ? 'City' : 'ZIP code' }}</dt><dd class="bd-break">{{ cityState(c) }}</dd></div> }
                @if (distance(c.distanceMiles); as far) { <div><dt>Distance</dt><dd>{{ far }}</dd></div> }
                <div><dt>Came from</dt><dd>{{ source(c.source) }}</dd></div>
              </dl>
            </section>
            <bd-observation-card kind="companies" [id]="c.id" />
            <section class="bd-card" aria-label="People">
              <div class="bd-card__head"><h2>People</h2>
                <span class="bd-actions"><bd-hint about="main-contact" />
                <button type="button" class="bd-btn" (click)="addingPerson.set(true)"><bd-icon name="plus" [size]="18" /> Add</button></span></div>
              @if (people.problem(); as problem) { <bd-problem [problem]="problem" (retry)="people.reload()" /> }
              <ul class="bd-divided">
                @for (p of members(); track p.id) {
                  <li class="person bd-row">
                    <div><div class="who"><a class="bd-row__open" [routerLink]="['/people', p.id]">{{ p.name }}</a>@if (p.isPrimaryContact) { <span class="bd-chip">Main contact</span> }@if (p.doNotContact) { <span class="bd-chip bd-chip--urgent">Do not contact</span> }</div>
                    @if (p.title) { <p class="bd-muted bd-small bd-break">{{ p.title }}</p> }</div>
                    <div class="bd-actions">
                      <bd-contact-actions [who]="{ companyId: c.id }" [methods]="personContact(p)" [doNotContact]="p.effectiveDoNotContact" (contacted)="contacted(c, $event)" (write)="messages.forCompany(c, { people: members(), person: p })" />
                      @if (!p.isPrimaryContact) { <button type="button" class="bd-btn bd-btn--quiet" [attr.aria-label]="'Make main contact: ' + p.name" (click)="makePrimary(c, p)">Make main contact</button> }
                    </div>
                    <bd-icon class="bd-row__more" name="right" />
                  </li>
                } @empty { @if (people.data()) { <li class="bd-muted">Nobody yet. Add who you talk to there: then you can call or email them from here.</li> } }
              </ul>
            </section>
            <bd-deals-card [company]="c" />
          </div>
        </div>
      </div>
      @if (editing()) { <bd-company-form [company]="c" (closed)="editing.set(false)" (saved)="editing.set(false)" /> }
      @if (addingPerson()) { <bd-person-form [startCompany]="c" (closed)="addingPerson.set(false)" (saved)="addingPerson.set(false)" /> }
    } @else if (details.problem(); as problem) {
      @if (problem.status === 404) {
        <div class="bd-stack"><bd-title help="not-found">We can't find this company</bd-title><p>It may have been deleted, or the link is wrong.</p><p><a class="bd-btn bd-btn--main" routerLink="/companies">See all companies</a></p></div>
      } @else { <bd-problem [problem]="problem" (retry)="details.reload()" /> }
    } @else { <bd-skeletons /> }
  `,
  styles: PAGE_STYLES,
})
export class CompanyPage {
  protected readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  protected readonly log = inject(LogService);
  protected readonly messages = inject(MessageService);
  private readonly emails = inject(EmailButtonService);

  readonly id = input.required<string>();
  protected readonly details = live(() => `company ${this.id()}`, () => this.api.company(this.id()), { fresh: true });
  protected readonly people = live(() => `company people ${this.id()}`, () => this.api.people({ companyId: this.id(), pageSize: 100 }), { fresh: true });
  protected readonly members = computed(() =>
    [...(this.people.data()?.items ?? [])].sort((a, b) => Number(b.isPrimaryContact) - Number(a.isPrimaryContact)),
  );
  protected readonly editing = signal(false);
  protected readonly addingPerson = signal(false);

  constructor() {
    captureHere(() => {
      const c = this.details.data()?.company;
      return c ? { companyId: c.id, companyName: c.name, personId: null, personName: null, doNotContact: c.doNotContact } : null;
    });
  }

  protected readonly guard = inject(ContactGuardService);
  protected callDone = (c: Company) => (): void => this.contacted(c, { type: ActivityType.Call });
  protected contact = companyContact;
  protected personContact = personContact;
  protected tel = telHref;
  protected web = httpUrl;
  protected short = shortUrl;
  protected source = (value: number): string => labelOf(SOURCES, value);
  protected place = (c: Company): string => [c.city, c.industry].filter(Boolean).join(' · ');
  protected cityState = (c: Company): string => [[c.city, c.state].filter(Boolean).join(', '), c.zipCode].filter(Boolean).join(' ');
  protected distance = distanceText;

  /** The company's own address. */
  protected writeTo(c: Company, address: string): void {
    const method = { href: mailHref(address), value: address, who: c.name };
    void this.emails.press({ companyId: c.id }, method, () => this.messages.forCompany(c, { people: this.members(), personId: '' }), () => this.contacted(c, { type: ActivityType.Email }));
  }

  protected contacted(company: Company, how: Contacted): void {
    this.log.forCompany(company, { ...how, people: this.members() });
  }

  protected async makePrimary(company: Company, person: Person): Promise<void> {
    try {
      await this.api.setPrimaryContact(company.id, person.id);
      this.toasts.show(`${person.name} is now the main contact.`);
    } catch (error) {
      this.toasts.failed(error);
    }
  }

  protected async remove(company: Company): Promise<void> {
    const sure = await this.confirm.ask({ title: `Delete ${company.name}?`, text: 'It disappears from your lists, with its notes and timeline.', yes: 'Delete company' });
    if (sure) await deleteRecord(company.name, () => this.api.deleteCompany(company.id), () => this.router.navigateByUrl('/companies'), this.confirm, this.toasts);
  }
}

@Component({
  selector: 'bd-person-page',
  imports: [ContactActions, DealsCard, HistoryCard, Icon, ObservationCard, PageTitle, PersonForm, ProblemCard, RecordLabels, RouterLink, Skeletons, TasksCard],
  template: `
    @if (person.data(); as p) {
      <div class="bd-stack">
        <a class="back" routerLink="/people"><bd-icon name="left" [size]="18" /> People</a>
        <section class="bd-card head" [attr.aria-label]="p.name">
          <div class="title">
            <div><bd-title help="person">{{ p.name }}</bd-title>
              @if (p.title || p.companyId) { <p class="bd-break">@if (p.title) {<span class="bd-muted">{{ p.title }}@if (p.companyId) {, }</span>}@if (p.companyId) {<a [routerLink]="['/companies', p.companyId]">{{ p.companyName }}</a>}</p> }
              @if (p.isPrimaryContact) { <span class="bd-chip">Main contact</span> }</div>
            <div class="bd-actions">
              <button type="button" class="bd-btn" (click)="editing.set(true)"><bd-icon name="edit" [size]="18" /> Edit</button>
              @if (account.isManager()) { <button type="button" class="bd-btn bd-btn--icon" aria-label="Delete person" (click)="remove(p)"><bd-icon name="trash" [size]="18" /></button> }
            </div>
          </div>
          <bd-record-labels kind="people" [id]="p.id" [name]="p.name" [status]="p.effectiveStatus" [statusFrom]="p.companyName" [inCharge]="p.inChargeUserId" [tags]="p.tags" [doNotContact]="p.effectiveDoNotContact" [ownDoNotContact]="p.doNotContact" />
          <div class="bd-actions">
            <button type="button" class="bd-btn bd-btn--main" (click)="log.forPerson(p)">What happened?</button>
            <bd-contact-actions [who]="{ personId: p.id }" [methods]="contact(p)" [doNotContact]="p.effectiveDoNotContact" (contacted)="log.forPerson(p, $event.type)" (write)="messages.forPerson(p)" />
            @if (!p.effectiveDoNotContact) { <button type="button" class="bd-btn" (click)="messages.forPerson(p)"><bd-icon name="edit" /> Write message</button> }
          </div>
        </section>

        <div class="columns">
          <div class="bd-stack">
            <bd-tasks-card [personId]="p.id" />
            <bd-history-card [personId]="p.id" [notesOnly]="true" />
            <bd-history-card [personId]="p.id" />
          </div>
          <div class="bd-stack side">
            <section class="bd-card" aria-label="Contact details">
              <div class="bd-card__head"><h2>Contact details</h2></div>
              <dl>
                @if (p.phone; as v) { <div><dt>Phone</dt><dd class="bd-break">@if (p.effectiveDoNotContact) { {{ v }} } @else { <a [href]="tel(v)" (click)="follow($event, p, call)">{{ v }}</a> }</dd></div> }
                @if (p.email; as v) { <div><dt>Email</dt><dd class="bd-break">@if (p.effectiveDoNotContact) { {{ v }} } @else { <button type="button" class="address" (click)="writeTo(p, v)">{{ v }}</button> }@if (p.emailFails) { <span class="fails bd-small">This address doesn't work</span> }</dd></div> }
                @if (p.linkedInUrl; as v) { <div><dt>LinkedIn</dt><dd class="bd-break">@if (!p.effectiveDoNotContact && web(v); as href) { <a [href]="href" target="_blank" rel="noopener noreferrer" (click)="follow($event, p, linkedIn)">{{ short(v) }}</a> } @else { {{ short(v) }} }</dd></div> }
                <div><dt>Came from</dt><dd>{{ source(p.source) }}</dd></div>
              </dl>
            </section>
            @if (!p.companyId) { <bd-observation-card kind="people" [id]="p.id" /> }
            <bd-deals-card [person]="p" [company]="companyOf(p)" />
          </div>
        </div>
      </div>
      @if (editing()) { <bd-person-form [person]="p" (closed)="editing.set(false)" (saved)="editing.set(false)" /> }
    } @else if (person.problem(); as problem) {
      @if (problem.status === 404) {
        <div class="bd-stack"><bd-title help="not-found">We can't find this person</bd-title><p>They may have been deleted, or the link is wrong.</p><p><a class="bd-btn bd-btn--main" routerLink="/people">See all people</a></p></div>
      } @else { <bd-problem [problem]="problem" (retry)="person.reload()" /> }
    } @else { <bd-skeletons /> }
  `,
  styles: PAGE_STYLES,
})
export class PersonPage {
  protected readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  protected readonly log = inject(LogService);
  protected readonly messages = inject(MessageService);
  private readonly emails = inject(EmailButtonService);

  readonly id = input.required<string>();
  protected readonly person = live(() => `person ${this.id()}`, () => this.api.person(this.id()), { fresh: true });
  protected readonly editing = signal(false);

  constructor() {
    captureHere(() => {
      const p = this.person.data();
      return p ? { personId: p.id, personName: p.name, companyId: p.companyId, companyName: p.companyName, doNotContact: p.effectiveDoNotContact } : null;
    });
  }

  protected readonly call = ActivityType.Call;
  protected readonly linkedIn = ActivityType.LinkedIn;
  private readonly guard = inject(ContactGuardService);
  protected follow(event: Event, p: Person, type: ActivityType): void {
    this.guard.follow(event, { personId: p.id }, () => this.log.forPerson(p, type));
  }
  protected web = httpUrl;
  protected short = shortUrl;
  protected contact: (p: Person) => ContactMethods = personContact;
  protected companyOf = (p: Person) => (p.companyId ? { id: p.companyId, name: p.companyName ?? '' } : null);
  protected tel = telHref;
  protected source = (value: number): string => labelOf(SOURCES, value);

  protected writeTo(p: Person, address: string): void {
    const method = { href: mailHref(address), value: address, who: p.name, personId: p.id };
    void this.emails.press({ personId: p.id }, method, () => this.messages.forPerson(p), () => this.log.forPerson(p, ActivityType.Email));
  }

  protected async remove(person: Person): Promise<void> {
    const sure = await this.confirm.ask({ title: `Delete ${person.name}?`, text: 'They disappear from your lists.', yes: 'Delete person' });
    if (sure) await deleteRecord(person.name, () => this.api.deletePerson(person.id), () => this.router.navigateByUrl('/people'), this.confirm, this.toasts);
  }
}

/** Leaves the page only once the record is gone; explains it when something still depends on it. */
export async function deleteRecord(name: string, remove: () => Promise<void>, leave: () => Promise<unknown>, confirm: ConfirmService, toasts: ToastService): Promise<void> {
  try {
    await remove();
    await leave();
    toasts.show(`${name} was deleted.`);
  } catch (error) {
    const problem = toProblem(error);
    if (problem.code === 'has_dependents') await confirm.tell(`${name} can't be deleted yet`, dependentsMessage(name, problem));
    else toasts.failed(error);
  }
}
