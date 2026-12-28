import { Injectable, computed, inject, signal } from '@angular/core';
import { Api } from './api';
import { AiState, AiStatus } from './models';

/** Whether the AI can be used now. Asked again after each use and when the settings change. */
@Injectable({ providedIn: 'root' })
export class AiService {
  private readonly api = inject(Api);
  readonly status = signal<AiStatus | null>(null);

  /** Why not, ready to show; null when it is on (or not known yet: then the call itself will tell). */
  readonly offBecause = computed(() => {
    const status = this.status();
    return status && status.state !== AiState.On ? status.message : null;
  });
  /** In the public demo: the only sentences there is an answer for. */
  readonly examples = computed(() => this.status()?.examples ?? []);
  readonly warning = computed(() => {
    const status = this.status();
    if (!status?.isNearCap || status.state !== AiState.On) return null;
    const which = status.usedTodayUsd >= status.dailyCapUsd * 0.8 ? "today's" : "this month's";
    return `The AI has used most of ${which} limit.`;
  });

  private loading: Promise<void> | null = null;

  load(): Promise<void> {
    return (this.loading = this.ask());
  }

  /** Waits for the first answer, if it isn't there yet, so that nothing is sent to an AI that is off. */
  async known(): Promise<void> {
    if (!this.status()) await this.loading;
  }

  private async ask(): Promise<void> {
    try {
      this.status.set(await this.api.aiStatus());
    } catch {
      this.status.set(null); // nothing depends on it
    }
  }
}
