import { Component, computed, input, output } from '@angular/core';
import { TagCount } from '../core/models';
import { Icon } from './icon';

/** Chooses tags one after the other; what is listed must have all of them. Each option says how many would be left. */
@Component({
  selector: 'bd-tag-filter',
  template: `
    <select #pick class="bd-input" name="tag" [attr.aria-label]="label()" (change)="add(pick)">
      <option value="">{{ chosen().length ? 'Add another tag' : none() }}</option>
      @for (t of options(); track t.tag) { <option [value]="t.tag">{{ t.tag }} ({{ t.count.toLocaleString('en-US') }})</option> }
    </select>
  `,
  styles: `:host { display: block; flex: 0 1 240px; min-width: 0; } @media (max-width: 599px) { :host { flex: 1 1 130px; } }`,
})
export class TagFilter {
  readonly chosen = input.required<string[]>();
  readonly known = input.required<TagCount[]>();
  readonly label = input('Filter by tag');
  /** What it says while none is chosen. */
  readonly none = input('Any tag');
  readonly tagsChosen = output<string[]>();
  protected readonly options = computed(() => this.known().filter((t) => !this.chosen().includes(t.tag)));

  protected add(select: HTMLSelectElement): void {
    const tag = select.value;
    select.value = '';
    if (tag) this.tagsChosen.emit([...this.chosen(), tag]);
  }
}

/** The chosen tags, each with a button to drop it. */
@Component({
  selector: 'bd-tag-chips',
  imports: [Icon],
  template: `
    @if (chosen().length) {
      <ul aria-label="Chosen tags">
        @for (tag of chosen(); track tag) {
          <li class="bd-chip">{{ tag }}<button type="button" [attr.aria-label]="'Remove filter: ' + tag" (click)="tagsChosen.emit(without(tag))"><bd-icon name="close" [size]="16" /></button></li>
        }
      </ul>
    }
  `,
  styles: `
    :host:empty { display: none; } /* none chosen: no gap either */
    ul { display: flex; flex-wrap: wrap; gap: var(--space-2); }
    li { padding: 0 0 0 14px; min-height: var(--tap); gap: 0; }
    button { width: var(--tap); height: var(--tap); display: grid; place-items: center; border: 0; background: none; border-radius: var(--radius-pill); }
  `,
})
export class TagChips {
  readonly chosen = input.required<string[]>();
  readonly tagsChosen = output<string[]>();
  protected without = (tag: string): string[] => this.chosen().filter((t) => t !== tag);
}
