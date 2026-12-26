import { Component, DestroyRef, ElementRef, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { APP_NAME } from '../app-info';
import { isFront, keepFocus, layers, removeLayer } from '../core/layers';
import { WelcomeService } from '../core/welcome.service';

const CARDS: readonly { title: string; text: string; picture: string; alt: string }[] = [
  {
    title: `What ${APP_NAME} does for you`,
    text: 'It remembers your customers for you: who they are, what you talked about, and when to call them again. You do the work. It keeps the list.',
    picture: 'welcome', alt: 'The top of Today. It says how many things need you, and what to start with.',
  },
  {
    title: 'Today: start here every morning',
    text: 'Today shows who needs you now, the most important first. Do the first one, then the next. When the list is empty, you are done.',
    picture: 'today', alt: 'The box "Do this first" with a customer who replied and a Reply button.',
  },
  {
    title: 'Companies and People: your address book',
    text: 'Companies are the businesses you sell to. People are who you talk to there. Open one to see everything that ever happened with them.',
    picture: 'companies', alt: 'A list of companies, each with its next step and buttons to call or email.',
  },
  {
    title: '“What happened?”: write it down',
    text: 'After a call, an email or a visit, write a few words. The app saves it with the right customer and reminds you to follow up.',
    picture: 'what-happened', alt: 'The box "What happened?" with one sentence in it.',
  },
  {
    title: 'Replies and reminders come to you',
    text: 'Connect your mailbox and the replies show up here. If nobody answers, the customer comes back to Today when it is time to try again.',
    picture: 'replies', alt: 'A new reply on the Activity page.',
  },
];

/** Five cards at most, the first time somebody signs in, and again from Help. Nothing in it is typed, so nothing can be lost. */
@Component({
  selector: 'bd-introduction',
  template: `
    <dialog #dialog class="bd-dialog" aria-labelledby="intro-title" (cancel)="$event.preventDefault(); done()">
      <div class="bd-dialog__body">
        <p class="bd-muted bd-small" aria-live="polite">{{ at() + 1 }} of {{ cards.length }}</p>
        <img [src]="'help/' + card().picture + '.png'" [alt]="card().alt" width="720" height="405" />
        <div class="words"><h2 id="intro-title" #title tabindex="-1" autofocus>{{ card().title }}</h2><p>{{ card().text }}</p></div>
        <div class="foot">
          <button type="button" class="bd-btn bd-btn--quiet" (click)="done()">Skip</button>
          <span class="bd-actions">
            @if (at() > 0) { <button type="button" class="bd-btn" (click)="go(-1)">Back</button> }
            @if (at() < cards.length - 1) { <button type="button" class="bd-btn bd-btn--main" (click)="go(1)">Next</button> }
            @else { <button type="button" class="bd-btn bd-btn--main" (click)="done()">Start</button> }
          </span>
        </div>
      </div>
    </dialog>
  `,
  styles: `
    img { display: block; width: 100%; height: auto; border: 1px solid var(--border); border-radius: var(--radius-control); background: var(--hover); }
    .words { display: grid; gap: var(--space-2); min-height: 118px; align-content: start; }
    h2 { font-size: 20px; }
    h2:focus-visible { outline: none; }
    .foot { display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); }
    .foot .bd-btn--quiet { margin-left: calc(-1 * var(--space-3)); }
    @media (max-width: 599px) { .words { min-height: 150px; } }
    @media (max-height: 560px) { img { max-height: 40dvh; object-fit: contain; } .words { min-height: 0; } }
  `,
  host: { '(document:keydown.escape)': 'onEscape($event)' },
})
export class Introduction {
  private readonly welcome = inject(WelcomeService);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly title = viewChild.required<ElementRef<HTMLElement>>('title');
  protected readonly cards = CARDS;
  protected readonly at = signal(0);
  protected readonly card = computed(() => CARDS[this.at()]);

  constructor() {
    const giveBack = keepFocus();
    afterNextRender(() => {
      layers.push(this);
      this.dialog().nativeElement.showModal();
    });
    inject(DestroyRef).onDestroy(() => {
      removeLayer(this);
      giveBack();
    });
  }

  protected go(step: number): void {
    this.at.update((n) => n + step);
    this.title().nativeElement.focus(); // read out again: the card changed
  }

  protected done(): void {
    void this.welcome.introductionSeen();
  }

  protected onEscape(event: Event): void {
    if (!isFront(this) || event.defaultPrevented) return;
    event.preventDefault();
    this.done();
  }
}
