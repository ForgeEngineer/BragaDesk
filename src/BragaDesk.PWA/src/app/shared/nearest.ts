import { Component, computed, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Paged } from '../core/models';

/** Above a list in the order "Nearest first": what is missing for it, and how many have no distance. */
@Component({
  selector: 'bd-nearest-note',
  imports: [RouterLink],
  template: `
    @if (noStart()) {
      <div class="bd-card" role="status"><p><strong>Where do you start from?</strong> To show the nearest first, the app has to know this. Until then the list is in the order of the names.</p>
        @if (account.isManager()) { <a class="bd-btn bd-btn--main" routerLink="/settings" fragment="startingPlace">Say where you start from</a> }
        @else { <p>Ask a manager to fill in “Where you start from” in Settings.</p> }</div>
    } @else if (only()) {
      <p class="line"><strong>Only {{ what() }} without a distance.</strong> <span>{{ why() }}</span> <button type="button" class="bd-btn" (click)="show.emit(false)">Show all {{ what() }}</button></p>
    } @else if (page()?.withoutDistance) {
      <p class="line" role="status"><span>{{ missing() }}</span> <button type="button" class="bd-btn" (click)="show.emit(true)">Show them</button></p>
    }
  `,
  styles: `
    :host:empty { display: none; }
    .bd-card { display: grid; gap: var(--space-3); justify-items: start; }
    .line { display: flex; flex-wrap: wrap; align-items: center; gap: var(--space-2) var(--space-3); }
    .line span { flex: 0 1 auto; min-width: 0; }
  `,
})
export class NearestNote {
  protected readonly account = inject(AccountService);
  readonly what = input.required<'companies' | 'people'>();
  /** This order is chosen. */
  readonly nearest = input(false);
  /** Only those without a distance are shown. */
  readonly only = input(false);
  readonly page = input<Paged<unknown>>();
  /** true: show only those without a distance. */
  readonly show = output<boolean>();

  /** Also when the place that was saved is no longer found: then the server counts no distances. */
  protected readonly noStart = computed(() => this.nearest() && !this.only() && (!this.account.settings()?.startingPlace || (!!this.page() && this.page()!.withoutDistance === undefined)));
  protected readonly why = computed(() => (this.what() === 'companies'
    ? 'Their city or ZIP code is missing, or it was not found. Open one and press Edit to add it.'
    : 'They have no company, or its city or ZIP code is missing or was not found.'));
  protected readonly missing = computed(() => {
    const n = this.page()!.withoutDistance!;
    const what = this.what() === 'companies' ? (n === 1 ? 'company has' : 'companies have') : n === 1 ? 'person has' : 'people have';
    return `${n.toLocaleString('en-US')} ${what} no distance and ${n === 1 ? 'comes' : 'come'} last.`;
  });
}
