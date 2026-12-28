import { Injectable, computed, inject, signal } from '@angular/core';
import { Api } from './api';
import { addDays, todayIn } from './dates';
import { DemoService } from './demo.service';
import { AccountSettings, Me, TeamMember } from './models';
import { Problem, toProblem } from './problem';

/** Who is signed in, the account's settings, and the account's "today". Loaded by the shell before any page shows. */
@Injectable({ providedIn: 'root' })
export class AccountService {
  private readonly api = inject(Api);
  private readonly demo = inject(DemoService);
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
    // Somebody joined, left or got another role: the screen follows without signing in again.
    const look = () => void this.lookAgain();
    setInterval(look, 30_000);
    document.addEventListener('visibilitychange', look);
    window.addEventListener('focus', look);
  }

  private looking = false;

  /** Asks who is on the team now. When that changed, everything on screen loads again. A failure changes nothing. */
  async lookAgain(): Promise<void> {
    if (!this.me() || this.looking || document.visibilityState !== 'visible') return;
    this.looking = true;
    try {
      const before = this.me();
      const me = await this.api.me();
      // Changed here in the meantime (a new name, the introduction seen): what is known here is newer.
      if (this.me() !== before || JSON.stringify(me) === JSON.stringify(before)) return;
      this.me.set(me);
      this.api.refresh();
    } catch {
      /* asked again soon */
    } finally {
      this.looking = false;
    }
  }

  /** The server decides again each time. This only says what to show. */
  readonly isManager = computed(() => this.me()?.role === 'Owner');

  /** Everybody in the account, the user first and called "You". */
  readonly team = computed<TeamMember[]>(() => {
    const me = this.me();
    const others = (me?.team ?? []).filter((t) => t.id !== me!.userId);
    return me ? [{ id: me.userId, name: 'You' }, ...others] : [];
  });
  /** With only one user, no screen says who did what. */
  readonly isTeam = computed(() => this.team().length > 1);

  /** Somebody who was removed. Their name stays on what they did, also when only one user is left. */
  readonly leftName = (userId: string | null | undefined): string | null => this.me()?.leftTeam?.find((t) => t.id === userId)?.name ?? null;

  /** "You", a teammate's name, or null: with one user, and when it is not known. */
  nameOf(userId: string | null | undefined): string | null {
    return (this.isTeam() && this.team().find((t) => t.id === userId)?.name) || this.leftName(userId);
  }

  async load(): Promise<void> {
    this.problem.set(null);
    try {
      const [me, settings] = await Promise.all([this.api.me(), this.api.settings()]);
      this.demo.remember(me.demo);
      this.me.set(me);
      this.settings.set(settings);
    } catch (error) {
      this.problem.set(toProblem(error));
    }
  }
}
