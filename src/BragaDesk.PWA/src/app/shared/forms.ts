import { Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api } from '../core/api';
import { Company, CompanyFields, Person, PersonFields, SOURCES } from '../core/models';
import { FormState } from '../core/form-state';
import { Modal } from './modal';
import { Picked, RecordPicker } from './record-picker';

interface Field<T> {
  name: keyof T & string;
  label: string;
  type?: string;
  wide?: boolean;
  required?: boolean;
  mode?: string;
}

const COMPANY_FIELDS: Field<CompanyFields>[] = [
  { name: 'name', label: 'Company name', wide: true, required: true },
  { name: 'phone', label: 'Phone', type: 'tel' },
  { name: 'email', label: 'Email', type: 'email' },
  { name: 'website', label: 'Website', mode: 'url' },
  { name: 'industry', label: 'What they do' },
  { name: 'city', label: 'City' },
  { name: 'state', label: 'State' },
  { name: 'zipCode', label: 'ZIP code' },
];

const PERSON_FIELDS: Field<PersonFields>[] = [
  { name: 'name', label: 'Name', wide: true, required: true },
  { name: 'title', label: 'Job title' },
  { name: 'phone', label: 'Phone', type: 'tel' },
  { name: 'email', label: 'Email', type: 'email' },
  { name: 'linkedInUrl', label: 'LinkedIn address', mode: 'url' },
];

const OTHER_SOURCE = 7;

@Component({
  selector: 'bd-company-form',
  imports: [FormsModule, Modal],
  template: `
    <bd-modal #window [heading]="company() ? 'Edit company' : 'New company'" help="company-form" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <div class="bd-form-grid">
          @for (f of fields; track f.name) {
            <label class="bd-field" [class.bd-wide]="f.wide"><span>{{ f.label }}&ngsp;@if (f.required) { <span class="bd-req">(required)</span> }</span>
              <input class="bd-input" [name]="f.name" [type]="f.type ?? 'text'" [attr.inputmode]="f.mode" autocomplete="off" [attr.aria-invalid]="!!form.errors()[f.name]" [(ngModel)]="values[f.name]" />
              @if (form.errors()[f.name]; as message) { <span class="bd-error">{{ message }}</span> }
            </label>
          }
          <label class="bd-field"><span>How they came to you</span>
            <select class="bd-input" name="source" [(ngModel)]="values.source">@for (s of sources; track s.value) { <option [ngValue]="s.value">{{ s.label }}</option> }</select>
          </label>
        </div>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class CompanyForm {
  private readonly api = inject(Api);
  readonly company = input<Company | null>(null);
  /** What a new one is called, when it was already typed somewhere else. */
  readonly startName = input('');
  readonly saved = output<Company>();
  readonly closed = output<void>();

  protected readonly fields = COMPANY_FIELDS;
  protected readonly sources = SOURCES;
  protected values: CompanyFields = { name: '', website: '', phone: '', email: '', industry: '', city: '', state: '', zipCode: '', source: OTHER_SOURCE };
  protected readonly form = new FormState();

  ngOnInit(): void {
    this.values.name = this.startName();
    const c = this.company();
    if (c) {
      this.values = {
        name: c.name, website: c.website ?? '', phone: c.phone ?? '', email: c.email ?? '', industry: c.industry ?? '',
        city: c.city ?? '', state: c.state ?? '', zipCode: c.zipCode ?? '', source: c.source,
      };
    }
  }

  protected async save(): Promise<void> {
    if (!this.values.name.trim()) return this.form.refuse({ name: 'Write the company name.' });
    await this.form.run(async () => {
      const c = this.company();
      this.saved.emit(await (c ? this.api.updateCompany(c.id, this.values) : this.api.createCompany(this.values)));
    });
  }
}

@Component({
  selector: 'bd-person-form',
  imports: [FormsModule, Modal, RecordPicker],
  template: `
    <bd-modal #window [heading]="firstAt() ? 'Who do you talk to there?' : person() ? 'Edit person' : 'New person'" [help]="firstAt() ? 'first-person' : 'person-form'" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        @if (firstAt(); as c) { <p class="bd-muted bd-break">{{ c.name }} is saved. This person becomes its main contact.</p> }
        <div class="bd-form-grid">
          @for (f of fields; track f.name) {
            <label class="bd-field" [class.bd-wide]="f.wide"><span>{{ f.label }}&ngsp;@if (f.required) { <span class="bd-req">(required)</span> }</span>
              <input class="bd-input" [name]="f.name" [type]="f.type ?? 'text'" [attr.inputmode]="f.mode" autocomplete="off" [attr.aria-invalid]="!!form.errors()[f.name]" [(ngModel)]="values[f.name]" />
              @if (form.errors()[f.name]; as message) { <span class="bd-error">{{ message }}</span> }
            </label>
          }
          @if (!firstAt()) { <label class="bd-field"><span>How they came to you</span>
            <select class="bd-input" name="source" [(ngModel)]="values.source">@for (s of sources; track s.value) { <option [ngValue]="s.value">{{ s.label }}</option> }</select>
          </label> }

          @if (!firstAt()) { <bd-record-picker class="bd-wide" kind="companies" label="Company" [(value)]="company" /> }
        </div>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">{{ firstAt() ? 'Skip' : 'Cancel' }}</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class PersonForm {
  private readonly api = inject(Api);
  readonly person = input<Person | null>(null);
  readonly startName = input('');
  /** The company a new person starts in. */
  readonly startCompany = input<Picked | null>(null);
  /** A company that was just added: this is the first person there, and becomes its main contact. "Skip" adds nobody. */
  readonly firstAt = input<Company | null>(null);
  /** Saved, while making them the main contact still failed: trying again must not add them twice. */
  private added: Person | null = null;
  readonly saved = output<Person>();
  readonly closed = output<void>();

  protected readonly fields = PERSON_FIELDS;
  protected readonly sources = SOURCES;
  protected values: PersonFields = { name: '', title: '', email: '', phone: '', linkedInUrl: '', source: OTHER_SOURCE };
  protected readonly company = signal<Picked | null>(null);
  protected readonly form = new FormState();

  ngOnInit(): void {
    const p = this.person();
    this.company.set(this.startCompany() ?? this.firstAt());
    this.values.source = this.firstAt()?.source ?? OTHER_SOURCE;
    this.values.name = this.startName();
    if (p) {
      this.values = { name: p.name, title: p.title ?? '', email: p.email ?? '', phone: p.phone ?? '', linkedInUrl: p.linkedInUrl ?? '', source: p.source };
      this.company.set(p.companyId ? { id: p.companyId, name: p.companyName ?? '' } : null);
    }
  }

  protected async save(): Promise<void> {
    if (!this.values.name.trim()) return this.form.refuse({ name: 'Write the name.' });
    await this.form.run(async () => this.saved.emit(await this.store()));
  }

  private async store(): Promise<Person> {
    const p = this.person();
    const companyId = this.company()?.id ?? null;
    const first = this.firstAt();
    if (first) {
      this.added = this.added ? await this.api.updatePerson(this.added.id, this.values) : await this.api.createPerson({ ...this.values, companyId });
      await this.api.setPrimaryContact(first.id, this.added.id);
      return this.added;
    }
    if (!p) return this.api.createPerson({ ...this.values, companyId });
    const saved = await this.api.updatePerson(p.id, this.values);
    if (companyId === p.companyId) return saved;
    return companyId ? this.api.moveToCompany(p.id, companyId) : this.api.removeFromCompany(p.id);
  }
}
