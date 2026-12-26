import { DestroyRef, Injectable, Signal, effect, inject, signal, untracked } from '@angular/core';
import { Api } from './api';
import { Problem, toProblem } from './problem';

export interface Live<T> {
  /** The latest data; while a new key loads, still the previous key's (unless `fresh`). */
  data: Signal<T | undefined>;
  loading: Signal<boolean>;
  problem: Signal<Problem | null>;
  reload(): void;
}

/** What each query last returned, so going Back shows the list at once while it is fetched again. In memory only. */
@Injectable({ providedIn: 'root' })
export class LiveCache {
  private readonly entries = new Map<string, unknown>();

  get = (key: string): unknown => this.entries.get(key);

  set(key: string, value: unknown): void {
    this.entries.delete(key);
    this.entries.set(key, value);
    if (this.entries.size > 60) this.entries.delete(this.entries.keys().next().value!);
  }
}

/**
 * Loads `load()` whenever `key()` changes and again after every write to the API. Answers that arrive late, for a key
 * no longer shown, are dropped. `fresh`: never show another key's data (a page about one record).
 */
export function live<T>(key: () => string, load: () => Promise<T>, options: { fresh?: boolean } = {}): Live<T> {
  const api = inject(Api);
  const cache = inject(LiveCache);
  const data = signal<T | undefined>(undefined);
  const loading = signal(true);
  const problem = signal<Problem | null>(null);
  let run = 0;
  inject(DestroyRef).onDestroy(() => run++);

  const start = async (current: string): Promise<void> => {
    const mine = ++run;
    const known = cache.get(current) as T | undefined;
    if (known !== undefined || options.fresh) data.set(known);
    loading.set(true);
    problem.set(null);
    try {
      const value = await load();
      if (mine !== run) return;
      cache.set(current, value);
      data.set(value);
    } catch (error) {
      if (mine !== run) return;
      problem.set(toProblem(error));
    }
    loading.set(false);
  };

  effect(() => {
    api.changes();
    const current = key();
    untracked(() => void start(current));
  });

  return { data, loading, problem, reload: () => void start(untracked(key)) };
}
