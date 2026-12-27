import { Component, computed, inject, input, model, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { inChargeText } from '../core/team';
import { InChargeFilter } from '../core/url-filters';
import { Hint } from './help';

/** "In charge: Ana". Nothing at all with one user. */
@Component({
  selector: 'bd-in-charge',
  template: `@if (account.isTeam()) {<span class="bd-small bd-muted bd-break">{{ text() }}</span>}`,
  styles: `:host:empty { display: none; }`,
})
export class InCharge {
  protected readonly account = inject(AccountService);
  readonly userId = input.required<string | null | undefined>();
  protected readonly text = computed(() => inChargeText(this.account.nameOf(this.userId())));
}

/** Above a list, in a team: "Everybody", "Mine", "Nobody's", or one teammate's. */
@Component({
  selector: 'bd-in-charge-filter',
  imports: [FormsModule, Hint],
  template: `
    @if (account.isTeam()) {
      <span class="bd-with-hint"><label><span>In charge</span>
        <select class="bd-input" name="inCharge" [ngModel]="chosen() ?? ''" (ngModelChange)="choose.emit($event || undefined)">
          <option value="">Everybody</option>
          <option value="me">Mine</option>
          <option value="nobody">Nobody's</option>
          @for (t of others(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }
        </select></label><bd-hint about="in-charge" /></span>
    }
  `,
  styles: `
    :host { min-width: 0; }
    :host:empty { display: none; }
    .bd-with-hint { max-width: 100%; }
    label { display: inline-flex; align-items: center; gap: var(--space-2); min-width: 0; font-weight: 600; font-size: 14px; }
    label > span { white-space: nowrap; }
    select { width: auto; min-width: 0; max-width: 240px; flex: 0 1 auto; }
  `,
})
export class InChargeFilterSelect {
  protected readonly account = inject(AccountService);
  readonly chosen = input.required<InChargeFilter>();
  readonly choose = output<InChargeFilter>();
  protected readonly others = computed(() => this.account.team().slice(1));
}

/** In a team: whose task it is. Starts with the user. */
@Component({
  selector: 'bd-who-does',
  imports: [FormsModule],
  template: `
    @if (account.isTeam()) {
      <label class="bd-field"><span>Who does it</span>
        <select class="bd-input" name="whoDoes" [(ngModel)]="value">@for (t of account.team(); track t.id) { <option [value]="t.id">{{ t.name }}</option> }</select></label>
    }
  `,
  styles: `:host:empty { display: none; }`,
})
export class WhoDoes {
  protected readonly account = inject(AccountService);
  readonly value = model.required<string>();
}
