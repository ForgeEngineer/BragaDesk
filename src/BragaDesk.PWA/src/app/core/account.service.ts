import { Injectable, computed, inject, signal } from '@angular/core';
import { Api } from './api';
import { addDays, todayIn } from './dates';
import { AccountSettings, Me } from './models';
import { Problem, toProblem } from './problem';

/** Who is signed in, the account's settings, and the account's "today". Loaded by the shell before any page shows. */
@Injectable({ providedIn: 'root' })
export class AccountService {
  private readonly api = inject(Api);
  private readonly now = signal(new Date());

  readonly me = signal<Me | null>(null);
  readonly settings = signal<AccountSettings | null>(null);
  readonly problem = signal<Problem | null>(null);

  readonly timeZone = computed(() => this.settings()?.timeZoneId ?? 'UTC');
  /** Changes by itself at the account's midnight. */
  readonly today = computed(() => todayIn(this.timeZone(), this.now()));
  readonly followUpOn = computed(() => addDays(this.today(), this.settings()?.followUpCadenceDays ?? 0));

  constructor() {
    const tick = () => this.now.set(new Date());
    setInterval(tick, 30_000);
    document.addEventListener('visibilitychange', tick);
  }

  readonly isOwner = computed(() => this.me()?.role === 'Owner');

  async load(): Promise<void> {
    this.problem.set(null);
    try {
      const [me, settings] = await Promise.all([this.api.me(), this.api.settings()]);
      this.me.set(me);
      this.settings.set(settings);
    } catch (error) {
      this.problem.set(toProblem(error));
    }
  }
}
