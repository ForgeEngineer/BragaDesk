import { Component, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { Api } from '../core/api';
import { FormState } from '../core/form-state';
import { Deal } from '../core/models';
import { parseMoney } from '../core/money';
import { ToastService } from '../core/toast.service';
import { Hint } from './help';
import { Modal } from './modal';
import { Found, Picked, RecordPicker } from './record-picker';

@Component({
  selector: 'bd-deal-form',
  imports: [FormsModule, Hint, Modal, RecordPicker],
  template: `
    <bd-modal #window [heading]="deal() ? 'Edit deal' : 'New deal'" help="deal-form" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <div class="bd-form-grid">
          <label class="bd-field bd-wide"><span>What the deal is about <span class="bd-req">(required)</span></span>
            <input class="bd-input" name="title" autocomplete="off" placeholder="Website for the new shop" [attr.aria-invalid]="!!form.errors()['title']" [(ngModel)]="title" />
            @if (form.errors()['title']; as m) { <span class="bd-error">{{ m }}</span> }</label>

          <div class="bd-wide who" role="group" aria-labelledby="who-help">
            <p class="bd-small bd-muted" id="who-help">Choose a company, a person or both <span class="bd-req">(required)</span></p>
            <div class="bd-form-grid">
              <bd-record-picker kind="companies" label="Company" [invalid]="!!form.errors()['companyId']" [(value)]="company" />
              <bd-record-picker kind="people" label="Person" [(value)]="person" (picked)="bringCompany($event)" />
            </div>
            @if (form.errors()['companyId'] ?? form.errors()['personId']; as m) { <p class="bd-error">{{ m }}</p> }
          </div>

          <label class="bd-field bd-wide"><span>Value in dollars, if you know it</span>
            <input class="bd-input" name="value" inputmode="decimal" autocomplete="off" [attr.aria-invalid]="!!form.errors()['value']" [(ngModel)]="value" />
            @if (form.errors()['value']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <div class="bd-field"><span class="bd-label"><label for="expires-on">Quote expires on</label><bd-hint about="expiry" /></span>
            <input class="bd-input" id="expires-on" type="date" name="expiresOn" [(ngModel)]="expiresOn" />
            @if (form.errors()['expiresOn']; as m) { <span class="bd-error">{{ m }}</span> }</div>
          <label class="bd-field"><span>Expected to close on</span>
            <input class="bd-input" type="date" name="expectedCloseOn" [(ngModel)]="expectedCloseOn" />
            @if (form.errors()['expectedCloseOn']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <label class="bd-field bd-wide"><span>Link to the proposal</span>
            <input class="bd-input" name="proposalUrl" inputmode="url" autocomplete="off" placeholder="https://" [attr.aria-invalid]="!!form.errors()['proposalUrl']" [(ngModel)]="proposalUrl" />
            @if (form.errors()['proposalUrl']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        </div>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save</button>
        </div>
      </form>
    </bd-modal>
  `,
  styles: `.who { display: grid; gap: var(--space-2); }`,
})
export class DealForm {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  readonly deal = input<Deal | null>(null);
  /** Who a new deal starts with. */
  readonly startCompany = input<Picked | null>(null);
  readonly startPerson = input<Picked | null>(null);
  readonly closed = output<void>();

  protected readonly form = new FormState();
  protected readonly title = signal('');
  protected readonly company = signal<Picked | null>(null);
  protected readonly person = signal<Picked | null>(null);
  protected readonly value = signal('');
  protected readonly expiresOn = signal<string | null>('');
  protected readonly expectedCloseOn = signal<string | null>('');
  protected readonly proposalUrl = signal('');

  ngOnInit(): void {
    const d = this.deal();
    this.company.set(d?.companyId ? { id: d.companyId, name: d.companyName ?? 'A deleted company' } : this.startCompany());
    this.person.set(d?.personId ? { id: d.personId, name: d.personName ?? 'A deleted person' } : this.startPerson());
    if (!d) return;
    this.title.set(d.title);
    this.value.set(d.value === null ? '' : String(d.value));
    this.expiresOn.set(d.expiresOn ?? '');
    this.expectedCloseOn.set(d.expectedCloseOn ?? '');
    this.proposalUrl.set(d.proposalUrl ?? '');
  }

  /** A person brings their company, unless one was chosen. */
  protected bringCompany(person: Found): void {
    if (!this.company() && person.companyId) this.company.set({ id: person.companyId, name: person.companyName ?? '' });
  }

  protected async save(): Promise<void> {
    const value = parseMoney(this.value());
    const errors: Record<string, string> = {
      ...(this.title().trim() ? {} : { title: 'Write what the deal is about.' }),
      ...(this.company() || this.person() ? {} : { companyId: 'Choose who the deal is with.' }),
      ...(value === undefined ? { value: 'Write an amount like 4800 or 4,800.50.' } : {}),
    };
    if (Object.keys(errors).length) return this.form.refuse(errors);

    await this.form.run(async () => {
      const deal = this.deal();
      const body = {
        title: this.title(),
        companyId: this.company()?.id ?? null,
        personId: this.person()?.id ?? null,
        value: value ?? null,
        expiresOn: this.expiresOn() || null,
        expectedCloseOn: this.expectedCloseOn() || null,
        proposalUrl: this.proposalUrl().trim() || null,
      };
      if (deal) await this.api.updateDeal(deal.id, body);
      else {
        const { id } = await this.api.createDeal(body);
        this.toasts.show('Deal added.', { label: 'Open', run: () => void this.router.navigate(['/deals', id]) });
      }
      this.closed.emit();
    });
  }
}

@Component({
  selector: 'bd-lost-form',
  imports: [FormsModule, Modal],
  template: `
    <bd-modal #window heading="Mark this deal as lost?" help="lose-deal" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <p class="bd-break">{{ deal().title }}</p>
        <label class="bd-field"><span>Why was it lost?</span>
          <textarea class="bd-input" name="reason" rows="3" placeholder="Too expensive, chose someone else…" [attr.aria-invalid]="!!form.errors()['reason']" [(ngModel)]="reason"></textarea>
          @if (form.errors()['reason']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Mark as lost</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class LostForm {
  private readonly api = inject(Api);
  private readonly toasts = inject(ToastService);
  readonly deal = input.required<Deal>();
  readonly closed = output<void>();
  protected readonly form = new FormState();
  protected readonly reason = signal('');

  protected async save(): Promise<void> {
    await this.form.run(async () => {
      await this.api.loseDeal(this.deal().id, this.reason());
      this.toasts.show('Marked as lost.');
      this.closed.emit();
    });
  }
}

@Component({
  selector: 'bd-next-step-form',
  imports: [FormsModule, Modal],
  template: `
    <bd-modal #window heading="What is the next step?" help="next-step" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <p class="bd-break bd-muted">{{ deal().title }}</p>
        <label class="bd-field"><span>What to do <span class="bd-req">(required)</span></span>
          <input class="bd-input" name="title" autocomplete="off" placeholder="Send the quote" [attr.aria-invalid]="!!form.errors()['title']" [(ngModel)]="title" />
          @if (form.errors()['title']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <label class="bd-field"><span>When</span><input class="bd-input" type="date" name="dueOn" [(ngModel)]="dueOn" /></label>
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
          <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Add</button>
        </div>
      </form>
    </bd-modal>
  `,
})
export class NextStepForm {
  private readonly api = inject(Api);
  readonly deal = input.required<Deal>();
  readonly closed = output<void>();
  protected readonly form = new FormState();
  protected readonly title = signal('');
  protected readonly dueOn = signal<string | null>('');

  protected async save(): Promise<void> {
    if (!this.title().trim()) return this.form.refuse({ title: 'Write what there is to do.' });
    await this.form.run(async () => {
      await this.api.createTask({ title: this.title(), dueOn: this.dueOn() || null, dealId: this.deal().id });
      this.closed.emit();
    });
  }
}
