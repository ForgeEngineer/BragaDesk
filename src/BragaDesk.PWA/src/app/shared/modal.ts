import { Component, DestroyRef, ElementRef, afterNextRender, inject, input, output, viewChild } from '@angular/core';
import { ConfirmService } from '../core/confirm.service';
import { isFront, layers, removeLayer } from '../core/layers';
import { ScreenKey } from '../help/keys';
import { HelpButton } from './help';
import { Icon } from './icon';

const isText = (target: EventTarget | null): target is HTMLInputElement | HTMLTextAreaElement =>
  target instanceof HTMLTextAreaElement || (target instanceof HTMLInputElement && !/^(checkbox|radio|button|submit)$/.test(target.type));

/** A field marked data-kept is saved on its own as soon as it is left: closing the window loses nothing of it. */
const isKept = (field: HTMLElement): boolean => 'kept' in field.dataset;

/**
 * A window on the browser's own <dialog>: focus stays inside and goes back afterwards. It closes ONLY with Close, Escape or its
 * own Cancel button (which calls `askToClose`), and asks first when something was typed. Never by a click, a drag or a scroll
 * bar: a press on the window's scroll bar is a press on the <dialog> itself, which looks just like one on the backdrop.
 */
@Component({
  selector: 'bd-modal',
  imports: [HelpButton, Icon],
  template: `
    <dialog #dialog class="bd-dialog" [attr.aria-label]="heading()" (cancel)="$event.preventDefault(); askToClose()" (close)="staysOpen()"
      (focusin)="note($event)" (input)="typed($event)">
      <div class="bd-dialog__body">
        <div class="bd-dialog__head">
          <span class="title"><h2 tabindex="-1" autofocus>{{ heading() }}</h2><bd-help-button [for]="help()" text="Help with this window" /></span>
          <button type="button" class="bd-btn bd-btn--quiet bd-btn--icon" aria-label="Close" (click)="askToClose()">
            <bd-icon name="close" />
          </button>
        </div>
        <ng-content />
      </div>
    </dialog>
  `,
  styles: `
    h2:focus-visible { outline: none; }
    .title { display: flex; align-items: center; gap: var(--space-1); min-width: 0; }
    h2 { min-width: 0; overflow-wrap: anywhere; }
  `,
  host: { '(document:keydown.escape)': 'onEscape($event)' },
})
export class Modal {
  private readonly confirm = inject(ConfirmService);
  readonly heading = input.required<string>();
  /** The section of screens.md that explains this window. */
  readonly help = input.required<ScreenKey>();
  /** What closing loses, said in the question. */
  readonly loses = input('What you wrote in this window will be lost.');
  /** False while closing loses nothing. */
  readonly asks = input(true);
  readonly closed = output<void>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  /** Each text field as it was before the user touched it. */
  private readonly before = new Map<HTMLInputElement | HTMLTextAreaElement, string>();
  private readonly touched = new Set<HTMLInputElement | HTMLTextAreaElement>();
  private asking = false;
  private gone = false;

  constructor() {
    afterNextRender(() => {
      layers.push(this);
      this.dialog().nativeElement.showModal();
    });
    inject(DestroyRef).onDestroy(() => {
      this.gone = true;
      removeLayer(this);
    });
  }

  /** Closes, unless something was typed and the user wants to keep it. True when it closed. */
  async askToClose(): Promise<boolean> {
    if (this.asking) return false;
    const field = document.activeElement;
    if (isText(field) && isKept(field)) field.blur(); // saved when it is left, and this may be the last chance
    if (this.asks() && this.hasTyped()) {
      this.asking = true;
      const sure = await this.confirm.ask({ title: 'Close without saving?', text: this.loses(), yes: 'Close', no: 'Keep writing' });
      this.asking = false;
      if (!sure || this.gone) return false;
    }
    this.closed.emit();
    return true;
  }

  /** Before the browser acts on it: the second Escape in a row would close the window whatever we say. */
  protected onEscape(event: Event): void {
    if (!isFront(this) || event.defaultPrevented) return;
    event.preventDefault();
    void this.askToClose();
  }

  /** The browser closed it by itself (the Back gesture of a phone, twice): it comes back, with the question. */
  protected staysOpen(): void {
    if (this.gone || this.dialog().nativeElement.open) return;
    this.dialog().nativeElement.showModal();
    void this.askToClose();
  }

  protected note(event: Event): void {
    if (isText(event.target) && !this.before.has(event.target)) this.before.set(event.target, event.target.value);
  }

  protected typed(event: Event): void {
    if (isText(event.target) && !isKept(event.target)) this.touched.add(event.target);
  }

  /** A field that is no longer there still counts: what was typed in it may be on the next step. */
  private hasTyped = (): boolean => [...this.touched].some((f) => f.value !== (this.before.get(f) ?? ''));
}
