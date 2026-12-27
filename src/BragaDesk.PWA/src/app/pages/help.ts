import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { HelpService } from '../core/help.service';
import { WelcomeService } from '../core/welcome.service';
import { isTopic } from '../help/keys';
import { searchTopics } from '../help/search';
import { Skeletons } from '../shared/bits';
import { HelpText } from '../shared/help-text';
import { PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';

/** /help: every topic, with a search. */
@Component({
  selector: 'bd-help-page',
  imports: [FormsModule, Icon, PageTitle, RouterLink, Skeletons],
  template: `
    <div class="bd-stack page">
      <bd-title help="help">Help</bd-title>
      <label class="bd-field"><span>What do you need help with?</span>
        <input class="bd-input" type="search" name="search" autocomplete="off" placeholder="reminder, email, import" [ngModel]="search()" (ngModelChange)="search.set($event)" /></label>
      @if (help.problem(); as problem) {
        <div class="bd-card" role="alert"><p>The help could not be loaded. {{ problem.message }}</p><button type="button" class="bd-btn bd-btn--main" (click)="help.load()">Try again</button></div>
      } @else if (found(); as list) {
        <p class="sr-only" role="status">{{ list.length === 1 ? '1 topic' : list.length + ' topics' }}</p>
        <ul class="bd-card bd-divided">
          @for (f of list; track f.topic.key) {
            <li><a [routerLink]="'/help/' + f.topic.key"><span class="text"><strong>{{ f.topic.title }}</strong><span class="bd-muted bd-small">{{ f.excerpt }}</span></span><bd-icon name="right" [size]="18" /></a></li>
          } @empty {
            <li class="none"><p>Nothing found for “{{ search() }}”. Try one other word.</p><button type="button" class="bd-btn" (click)="search.set('')">Show all topics</button></li>
          }
        </ul>
      } @else { <bd-skeletons [count]="4" /> }
      <div class="bd-card again"><p>New here, or want a quick reminder?</p><button type="button" class="bd-btn" (click)="welcome.showIntroduction()">Show the introduction again</button></div>
    </div>
  `,
  styles: `
    .page { max-width: 760px; }
    ul { margin: 0; padding-block: var(--space-1); list-style: none; }
    li a { display: flex; align-items: center; justify-content: space-between; gap: var(--space-3); min-height: 64px; padding: var(--space-3) 0; color: var(--text); text-decoration: none; }
    li a:hover strong { text-decoration: underline; }
    .text { display: grid; gap: 2px; min-width: 0; }
    .text .bd-small { display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; overflow: hidden; }
    .none, .again, [role='alert'] { display: grid; gap: var(--space-3); justify-items: start; }
    .none { padding: var(--space-3) 0; }
  `,
})
export class HelpPage {
  protected readonly help = inject(HelpService);
  protected readonly welcome = inject(WelcomeService);
  protected readonly search = signal('');
  protected readonly found = computed(() => {
    const content = this.help.content();
    if (!content || !this.help.ready()) return null;
    return searchTopics(this.help.topics().map((t) => ({ ...t, body: this.help.filled(t.body) })), this.search());
  });

  constructor() {
    void this.help.load();
  }
}

/** /help/deals: one topic. */
@Component({
  selector: 'bd-help-topic-page',
  imports: [HelpText, PageTitle, RouterLink, Skeletons],
  template: `
    <div class="bd-stack page">
      <p><a class="bd-btn bd-btn--quiet back" routerLink="/help">All help topics</a></p>
      @if (help.problem(); as problem) {
        <bd-title help="help">Help</bd-title>
        <div class="bd-card" role="alert"><p>The help could not be loaded. {{ problem.message }}</p><button type="button" class="bd-btn bd-btn--main" (click)="help.load()">Try again</button></div>
      } @else if (!help.ready()) { <bd-skeletons [count]="3" /> }
      @else if (topic(); as t) { <bd-title help="help">{{ t.title }}</bd-title><div class="bd-card text"><bd-help-text [markdown]="t.body" /></div> }
      @else { <bd-title help="help">There is no such help topic</bd-title><p>The link may be old. All topics are one step back.</p> }
    </div>
  `,
  styles: `.page { max-width: 760px; } .back { margin-left: calc(-1 * var(--space-3)); } .text { padding: var(--space-5); } @media (max-width: 599px) { .text { padding: var(--space-4); } }`,
})
export class HelpTopicPage {
  protected readonly help = inject(HelpService);
  private readonly key = toSignal(inject(ActivatedRoute).paramMap.pipe(map((p) => p.get('topic'))));
  protected readonly topic = computed(() => {
    const key = this.key();
    return isTopic(key) ? this.help.content()?.topic(key) : undefined;
  });

  constructor() {
    void this.help.load();
  }
}
