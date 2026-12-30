import { Injectable, signal } from '@angular/core';
import { toProblem } from './problem';

export interface Toast {
  id: number;
  /** Empty: the action says it all, and is the message. */
  text: string;
  urgent: boolean;
  action?: { label: string; run: () => void };
  /** What one may want to do next, beside the action. */
  more?: { label: string; run: () => void };
}

@Injectable({ providedIn: 'root' })
export class ToastService {
  private next = 1;
  readonly toasts = signal<Toast[]>([]);

  show(text: string, action?: Toast['action'], options: { stay?: boolean; more?: Toast['more'] } = {}): number {
    // Two things to choose from take longer to read, and to reach with the keyboard.
    return this.add({ text, action, more: options.more, urgent: false }, options.stay ? 0 : options.more ? 20_000 : action ? 8000 : 4000);
  }

  /** Something the user asked for did not happen. */
  failed(error: unknown, what = ''): void {
    this.add({ text: `${what} ${toProblem(error).message}`.trim(), urgent: true }, 8000);
  }

  /** The same, already in words. */
  problem(text: string): void {
    this.add({ text, urgent: true }, 8000);
  }

  dismiss(id: number): void {
    this.toasts.update((all) => all.filter((t) => t.id !== id));
  }

  private add(toast: Omit<Toast, 'id'>, milliseconds: number): number {
    const id = this.next++;
    this.toasts.update((all) => [...all.slice(-2), { ...toast, id }]);
    if (milliseconds) setTimeout(() => this.dismiss(id), milliseconds);
    return id;
  }
}
