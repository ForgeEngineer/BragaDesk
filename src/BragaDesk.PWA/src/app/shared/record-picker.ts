import { Component, ElementRef, Injector, afterNextRender, inject, input, model, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, RecordKind } from '../core/api';
import { toProblem } from '../core/problem';

export interface Picked {
  id: string;
  name: string;
}

export interface Found extends Picked {
  note: string;
  companyId?: string | null;
  companyName?: string | null;
  doNotContact: boolean;
}

let count = 0;

/** Finds one company or person by name; what is chosen can be removed again. */
@Component({
  selector: 'bd-record-picker',
  imports: [FormsModule],
  template: `
    @if (value(); as v) {
      <span>{{ label() }}</span>
      <div class="picked"><span class="bd-break">{{ v.name }}</span><button type="button" class="bd-btn" [attr.aria-label]="'Remove ' + v.name" (click)="choose(null)">Remove</button></div>
    } @else {
      <label [for]="id">{{ label() }}</label>
      <input class="bd-input" [id]="id" [placeholder]="kind() === 'companies' ? 'Search your companies' : 'Search your people'" autocomplete="off"
        [attr.aria-invalid]="invalid()" [ngModel]="search()" (ngModelChange)="find($event)" [ngModelOptions]="{ standalone: true }" />
      @for (f of found(); track f.id) {
        <button type="button" class="bd-btn found" (click)="choose(f)">{{ f.name }}@if (f.note) { <span class="bd-muted">· {{ f.note }}</span> }</button>
      }
      <span role="status">@if (message(); as text) { <span class="bd-muted bd-small">{{ text }}</span> }</span>
    }
  `,
  styles: `
    .picked { display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); font-weight: 600; }
    .found { justify-content: flex-start; white-space: normal; text-align: left; }
  `,
  host: { class: 'bd-field' },
})
export class RecordPicker {
  private readonly api = inject(Api);
  private readonly injector = inject(Injector);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly kind = input.required<RecordKind>();
  readonly label = input.required<string>();
  readonly invalid = input(false);
  readonly value = model<Picked | null>(null);
  readonly picked = output<Found>();

  protected readonly id = `picker-${++count}`;
  /** What is typed in it now. */
  readonly search = signal('');
  protected readonly found = signal<Found[]>([]);
  protected readonly message = signal('');
  private timer?: ReturnType<typeof setTimeout>;

  protected find(text: string): void {
    this.search.set(text);
    clearTimeout(this.timer);
    this.timer = setTimeout(async () => {
      const query = text.trim();
      try {
        const found = query ? await this.look(query) : [];
        if (this.search() !== text) return;
        this.found.set(found);
        this.message.set(query && !found.length ? `No ${this.kind() === 'companies' ? 'company' : 'person'} with that name.` : '');
      } catch (error) {
        this.message.set(toProblem(error).message);
      }
    }, 250);
  }

  private async look(search: string): Promise<Found[]> {
    if (this.kind() === 'companies') {
      const { items } = await this.api.companies({ search, pageSize: 5 });
      return items.map((c) => ({ id: c.id, name: c.name, note: c.city ?? '', doNotContact: c.doNotContact }));
    }
    const { items } = await this.api.people({ search, pageSize: 5 });
    return items.map((p) => ({ id: p.id, name: p.name, note: p.companyName ?? '', companyId: p.companyId, companyName: p.companyName, doNotContact: p.effectiveDoNotContact }));
  }

  protected choose(found: Found | null): void {
    this.value.set(found && { id: found.id, name: found.name });
    this.search.set('');
    this.found.set([]);
    if (found) this.picked.emit(found);
    // What was clicked is gone: the keyboard goes on from what took its place.
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>('input, button')?.focus(), { injector: this.injector });
  }
}
