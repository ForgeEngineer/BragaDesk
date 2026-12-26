import { Injectable, signal } from '@angular/core';

export interface Question {
  title: string;
  text: string;
  /** The button that goes ahead; missing when there is nothing to decide, only something to know. */
  yes?: string;
  no: string;
  danger: boolean;
  answer: (yes: boolean) => void;
}

/** The app's own confirm dialog (never window.confirm). */
@Injectable({ providedIn: 'root' })
export class ConfirmService {
  readonly question = signal<Question | null>(null);

  ask(q: { title: string; text: string; yes: string; no?: string; danger?: boolean }): Promise<boolean> {
    return this.open({ no: 'Cancel', danger: true, ...q });
  }

  /** Explains why something can't be done. */
  async tell(title: string, text: string): Promise<void> {
    await this.open({ title, text, no: 'OK', danger: false });
  }

  private open(q: Omit<Question, 'answer'>): Promise<boolean> {
    this.question()?.answer(false);
    return new Promise((resolve) =>
      this.question.set({
        ...q,
        answer: (yes) => {
          this.question.set(null);
          resolve(yes);
        },
      }),
    );
  }
}
