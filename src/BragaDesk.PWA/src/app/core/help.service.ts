import { Injectable, computed, inject, signal } from '@angular/core';
import { ScreenKey, TopicKey, WordKey } from '../help/keys';
import type { HelpContent, HelpNumbers } from '../help/content';
import { AccountService } from './account.service';
import { Api } from './api';
import { AuthService } from './auth.service';
import { Problem, toProblem } from './problem';

export type HelpView = { kind: 'screen'; key: ScreenKey } | { kind: 'topic'; key: TopicKey } | { kind: 'topics' };

/** What the side panel shows, and the help itself. The texts come with the app; the numbers in them from the settings, each time. */
@Injectable({ providedIn: 'root' })
export class HelpService {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);
  private readonly account = inject(AccountService);
  private readonly path = signal<HelpView[]>([]);
  private fill: (text: string, numbers: HelpNumbers) => string = (text) => text;

  readonly content = signal<HelpContent | null>(null);
  readonly numbers = signal<HelpNumbers | null>(null);
  readonly problem = signal<Problem | null>(null);
  readonly view = computed(() => this.path().at(-1) ?? null);
  readonly canGoBack = computed(() => this.path().length > 1);

  /** The topics speak of the user's own numbers, so they are only for somebody who is signed in. */
  readonly hasTopics = computed(() => this.auth.state() === 'signedIn');

  open(view: HelpView): void {
    this.path.set([view]);
    void this.load();
  }

  go = (view: HelpView): void => this.path.update((all) => [...all, view]);
  back = (): void => this.path.update((all) => all.slice(0, -1));
  close = (): void => this.path.set([]);

  async load(): Promise<void> {
    this.problem.set(null);
    try {
      // Before signing in there are no settings, and the help for those two pages mentions no number.
      const signedIn = this.auth.state() === 'signedIn';
      const [content, numbers] = await Promise.all([import('../help/content'), signedIn ? this.api.helpNumbers() : Promise.resolve({})]);
      this.fill = content.fill;
      this.numbers.set({ ...numbers, team: this.account.isTeam() ? 1 : 0 });
      if (!this.content()) this.content.set(new content.HelpContent());
    } catch (error) {
      if (!this.content() || !this.numbers()) this.problem.set(toProblem(error));
    }
  }

  readonly ready = computed(() => !!this.content() && !!this.numbers());
  /** Working as a team is explained to a team. */
  readonly topics = computed(() => (this.content()?.topics ?? []).filter((t) => t.key !== 'team' || this.account.isTeam()));
  /** The text with this user's own numbers in it. */
  filled = (text: string): string => this.fill(text, this.numbers() ?? {});
  word = (key: WordKey): string => this.filled(this.content()?.word(key) ?? '');
}
