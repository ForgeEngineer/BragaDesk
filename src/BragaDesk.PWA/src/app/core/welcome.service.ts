import { Injectable, computed, inject, signal } from '@angular/core';
import { AccountService } from './account.service';
import { Api } from './api';
import { GettingStarted } from './models';

/** The introduction (once, or again from Help) and the "Getting started" list. What was put away is remembered with the user. */
@Injectable({ providedIn: 'root' })
export class WelcomeService {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly again = signal(false);

  readonly showsIntroduction = computed(() => this.again() || this.account.me()?.introductionSeen === false);
  readonly showsGettingStarted = computed(() => this.account.me()?.gettingStartedHidden === false);

  showIntroduction(): void {
    this.again.set(true);
  }

  async introductionSeen(): Promise<void> {
    this.again.set(false);
    if (!this.account.me()?.introductionSeen) await this.finish(1, { introductionSeen: true });
  }

  hideGettingStarted = (): Promise<void> => this.finish(2, { gettingStartedHidden: true });

  isDone = (steps: GettingStarted): boolean => Object.values(steps).every(Boolean);

  private async finish(part: 1 | 2, change: { introductionSeen: true } | { gettingStartedHidden: true }): Promise<void> {
    this.account.me.update((me) => me && { ...me, ...change }); // gone at once
    try {
      await this.api.finishWelcome(part);
    } catch {
      /* not remembered, so it is shown once more next time */
    }
  }
}
