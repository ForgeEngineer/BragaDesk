import { Injectable, inject, linkedSignal, signal, untracked } from '@angular/core';
import { AccountService } from './account.service';
import { Api } from './api';

export const PAGE = 10;

/** The number in the menu, and how much of Today is shown: going away and back keeps it, a new day starts over. */
@Injectable({ providedIn: 'root' })
export class TodayService {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private run = 0;

  readonly count = signal<number | null>(null);
  readonly take = linkedSignal({ source: this.account.today, computation: () => PAGE });
  /** Suggestions on top of the daily number. */
  readonly moreNew = linkedSignal({ source: this.account.today, computation: () => 0 });

  /** Call from an effect: asks again after every change. On the Today page the page's own answer has the number. */
  keepCount(onTodayPage: boolean): void {
    this.api.changes();
    this.account.today();
    const ready = this.account.settings() !== null;
    const mine = ++this.run;
    if (onTodayPage || !ready) return;
    void untracked(async () => {
      try {
        const { count } = await this.api.todayCount();
        if (mine === this.run) this.count.set(count);
      } catch {
        // The page itself says what is wrong; the number just stays as it was.
      }
    });
  }
}
