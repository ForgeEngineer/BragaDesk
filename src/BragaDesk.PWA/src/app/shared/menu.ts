import { ChangeDetectorRef, Component, ElementRef, inject, input, signal } from '@angular/core';
import { Icon, IconName } from './icon';

/** A button that opens a short list of actions. The actions are projected `<button class="bd-btn">` elements. */
@Component({
  selector: 'bd-menu',
  imports: [Icon],
  template: `
    <button type="button" class="bd-btn" [class.bd-btn--icon]="!text()" [class.bd-btn--quiet]="!text()" [class.bd-btn--main]="strong()" [attr.aria-label]="label()"
      [attr.aria-expanded]="open()" (click)="toggle()">
      @if (icon(); as name) { <bd-icon [name]="name" /> }
      {{ text() }}
    </button>
    @if (open()) {
      <div class="list" [style.right.px]="-shift()" role="group" [attr.aria-label]="label()" (click)="open.set(false)"><ng-content /></div>
    }
  `,
  styles: `
    :host { position: relative; display: inline-flex; }
    .list {
      position: absolute; z-index: 10; top: calc(100% + 4px); right: 0; width: max-content; min-width: 190px; max-width: calc(100vw - 16px); display: grid; padding: var(--space-1);
      background: var(--card); border: 1px solid var(--field-border); border-radius: var(--radius-control); box-shadow: var(--shadow);
    }
    .list ::ng-deep .bd-btn { white-space: nowrap; border-color: transparent; justify-content: flex-start; }
  `,
  host: {
    '(document:click)': 'onOutside($event)',
    '(keydown.escape)': 'close()',
    '(window:resize)': 'place()',
  },
})
export class Menu {
  /** What the menu is, for screen readers; `text` is what the button shows (else only the icon). It starts with `text`. */
  readonly label = input.required<string>();
  readonly text = input('');
  readonly icon = input<IconName | null>(null);
  /** The main action of its place. */
  readonly strong = input(false);
  protected readonly open = signal(false);
  /** How far the list moves to the right so none of it is off the left edge of the page. */
  protected readonly shift = signal(0);
  private readonly changes = inject(ChangeDetectorRef);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  protected toggle(): void {
    this.open.set(!this.open());
    // Drawn now, not at the next render: a Tab pressed right after Enter would skip past a list that is not there yet.
    this.changes.detectChanges();
    this.place();
  }

  protected place(): void {
    const list = this.host.nativeElement.querySelector('.list');
    if (!list) return;
    const edge = (this.host.nativeElement.closest('main')?.getBoundingClientRect().left ?? 0) + 8; // not over the side menu either
    this.shift.set(Math.max(0, edge - (this.host.nativeElement.getBoundingClientRect().right - list.getBoundingClientRect().width)));
  }

  protected onOutside(event: Event): void {
    if (!this.host.nativeElement.contains(event.target as Node)) this.open.set(false);
  }

  protected close(): void {
    if (!this.open()) return;
    this.open.set(false);
    this.host.nativeElement.querySelector('button')?.focus();
  }
}
