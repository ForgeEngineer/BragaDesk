import { Component, inject } from '@angular/core';
import { ConfirmService } from '../core/confirm.service';
import { Toast, ToastService } from '../core/toast.service';
import { Icon } from './icon';
import { Modal } from './modal';

@Component({
  selector: 'bd-confirm',
  imports: [Modal],
  template: `
    @if (confirm.question(); as q) {
      <bd-modal [heading]="q.title" help="confirm" (closed)="q.answer(false)">
        <p>{{ q.text }}</p>
        <div class="bd-actions bd-actions--end bd-dialog__foot">
          <button type="button" class="bd-btn" [class.bd-btn--main]="!q.yes" (click)="q.answer(false)">{{ q.no }}</button>
          @if (q.yes) {
            <button type="button" class="bd-btn" [class.bd-btn--danger]="q.danger" [class.bd-btn--main]="!q.danger" (click)="q.answer(true)">{{ q.yes }}</button>
          }
        </div>
      </bd-modal>
    }
  `,
})
export class ConfirmDialog {
  protected readonly confirm = inject(ConfirmService);
}

@Component({
  selector: 'bd-toasts',
  imports: [Icon],
  template: `
    <div role="status" aria-live="polite">
      @for (toast of service.toasts(); track toast.id) {
        <div class="toast" [class.urgent]="toast.urgent" [class.two]="toast.more">
          @if (toast.text) { <span class="bd-break">{{ toast.text }}</span> }
          @if (toast.action; as action) {
            <button type="button" class="bd-btn bd-btn--quiet" (click)="run(toast, action)">{{ action.label }}</button>
          }
          @if (toast.more; as more) {
            <button type="button" class="bd-btn bd-btn--quiet" (click)="run(toast, more)">{{ more.label }}</button>
          }
          <button type="button" class="bd-btn bd-btn--quiet bd-btn--icon" aria-label="Dismiss" (click)="service.dismiss(toast.id)"><bd-icon name="close" [size]="18" /></button>
        </div>
      }
    </div>
  `,
  styles: `
    [role='status'] {
      position: fixed; z-index: 30; inset: auto 0 calc(var(--space-4) + env(safe-area-inset-bottom)); display: grid; gap: var(--space-2);
      justify-items: center; padding: 0 var(--space-4); pointer-events: none;
    }
    @media (max-width: 899px) { [role='status'] { bottom: calc(var(--bottom-nav) + var(--space-3) + env(safe-area-inset-bottom)); } }
    .toast {
      display: flex; align-items: center; gap: var(--space-1); max-width: 520px; min-width: 0; padding: var(--space-1) var(--space-1) var(--space-1) var(--space-4);
      background: var(--card); border: 1px solid var(--field-border); border-radius: var(--radius-control); box-shadow: var(--shadow); font-weight: 600; pointer-events: auto;
    }
    .two { flex-wrap: wrap; }
    .urgent { border-color: var(--urgent); color: var(--urgent); }
  `,
})
export class Toasts {
  protected readonly service = inject(ToastService);

  protected run(toast: Toast, action: NonNullable<Toast['action']>): void {
    this.service.dismiss(toast.id);
    action.run();
  }
}
