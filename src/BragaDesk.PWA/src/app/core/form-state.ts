import { ElementRef, Injector, afterNextRender, inject, signal } from '@angular/core';
import { toProblem } from './problem';

/** What every form does: one save at a time, messages next to their fields, and the first wrong field gets the focus. */
export class FormState {
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);

  readonly busy = signal(false);
  readonly errors = signal<Record<string, string>>({});
  /** A problem that belongs to no field. */
  readonly error = signal('');

  /** Something the form itself can see is wrong. Nothing is sent. */
  refuse(errors: Record<string, string>): void {
    this.error.set('');
    this.errors.set(errors);
    afterNextRender(() => this.host.nativeElement.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus(), { injector: this.injector });
  }

  /** True when it went well. */
  async run(action: () => Promise<unknown>): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true);
    this.error.set('');
    this.errors.set({});
    try {
      await action();
      return true;
    } catch (error) {
      const problem = toProblem(error);
      if (Object.keys(problem.fields).length) this.refuse(problem.fields);
      else this.error.set(problem.message);
      return false;
    } finally {
      this.busy.set(false);
    }
  }
}
