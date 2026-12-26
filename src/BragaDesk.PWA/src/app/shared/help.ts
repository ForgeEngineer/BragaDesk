import { Component, DestroyRef, ElementRef, afterNextRender, computed, inject, input, signal, viewChild } from '@angular/core';
import { HelpService } from '../core/help.service';
import { isFront, keepFocus, layers, removeLayer } from '../core/layers';
import { ScreenKey, TopicKey, WORDS, WordKey } from '../help/keys';
import { HelpText } from './help-text';
import { Icon } from './icon';

/** The "?" next to the title of a page or a window: opens the side panel, over whatever is being typed. */
@Component({
  selector: 'bd-help-button',
  imports: [Icon],
  template: `<button type="button" class="bd-btn bd-btn--quiet bd-btn--icon" (click)="help.open({ kind: 'screen', key: for() })"><bd-icon name="help" [size]="22" /><span class="sr-only">{{ text() }}</span></button>`,
  styles: `:host { position: relative; display: inline-flex; flex: none; }`,
})
export class HelpButton {
  protected readonly help = inject(HelpService);
  readonly for = input.required<ScreenKey>();
  readonly text = input('Help with this page');
}

/** The title of a page, with its "?". */
@Component({
  selector: 'bd-title',
  imports: [HelpButton],
  template: `<h1><ng-content /></h1><bd-help-button [for]="help()" />`,
  styles: `
    :host { display: flex; align-items: center; gap: var(--space-1); min-width: 0; }
    h1 { min-width: 0; }
  `,
})
export class PageTitle {
  readonly help = input.required<ScreenKey>();
}

/** A small "?" next to a word that isn't obvious: says what it means, right there. */
@Component({
  selector: 'bd-hint',
  imports: [HelpText, Icon],
  template: `
    <button #button type="button" class="bd-btn bd-btn--quiet bd-btn--icon" [attr.aria-expanded]="open()" (click)="toggle()"><bd-icon name="help" [size]="18" /><span class="sr-only">Explain: {{ word() }}</span></button>
    @if (open()) {
      <div #bubble popover="manual" class="bubble bd-small" role="note" [style.left.px]="left()" [style.top.px]="top()">
        <strong>{{ word() }}</strong>
        @if (help.ready()) { <bd-help-text [markdown]="help.content()!.word(about()) ?? ''" links="panel" [placesAsText]="true" (topic)="read($event)" /> }
        @else if (help.problem()) { <p>The help could not be loaded. Close this and try again.</p> }
        @else { <p>Loading…</p> }
      </div>
    }
  `,
  styles: `
    :host { position: relative; display: inline-flex; flex: none; }
    .bd-btn { min-width: var(--tap); }
    .bubble {
      position: fixed; inset: auto; margin: 0; width: min(320px, calc(100vw - 16px)); max-height: 60dvh; overflow: auto; padding: var(--space-3) var(--space-4) var(--space-4);
      background: var(--card); color: var(--text); border: 1px solid var(--field-border); border-radius: var(--radius-control); box-shadow: var(--shadow);
      font-weight: 500; line-height: 1.5; text-align: left; white-space: normal;
    }
    .bubble > strong { display: block; margin-bottom: var(--space-1); font-size: 15px; }
  `,
  host: {
    '(document:keydown.escape)': 'onEscape($event)',
    '(document:pointerdown)': 'onOutside($event)',
    '(document:scroll.capture)': 'onScroll($event)',
    '(window:resize)': 'close()',
  },
})
export class Hint {
  protected readonly help = inject(HelpService);
  readonly about = input.required<WordKey>();
  protected readonly word = computed(() => WORDS[this.about()]);
  protected readonly open = signal(false);
  protected readonly left = signal(0);
  protected readonly top = signal(0);
  private readonly button = viewChild.required<ElementRef<HTMLButtonElement>>('button');
  private readonly bubble = viewChild<ElementRef<HTMLElement>>('bubble');
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  constructor() {
    inject(DestroyRef).onDestroy(() => removeLayer(this));
  }

  protected async toggle(): Promise<void> {
    if (this.open()) return this.close();
    this.open.set(true);
    layers.push(this);
    await this.help.load();
    // Drawn with the text in it, so that its size is known.
    setTimeout(() => this.place());
  }

  protected close(): void {
    if (!this.open()) return;
    this.open.set(false);
    removeLayer(this);
  }

  protected read(topic: TopicKey): void {
    this.close();
    this.help.open({ kind: 'topic', key: topic });
  }

  protected onEscape(event: Event): void {
    if (!this.open() || !isFront(this) || event.defaultPrevented) return;
    event.preventDefault();
    this.close();
    this.button().nativeElement.focus();
  }

  protected onOutside(event: Event): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node)) this.close();
  }

  protected onScroll(event: Event): void {
    if (this.open() && !this.host.nativeElement.contains(event.target as Node)) this.close();
  }

  /** Under the button, or above it, and never off the screen. In the browser's top layer, so no window cuts it off. */
  private place(): void {
    const bubble = this.bubble()?.nativeElement;
    if (!bubble) return;
    if (!bubble.matches(':popover-open')) bubble.showPopover();
    const at = this.button().nativeElement.getBoundingClientRect();
    const size = bubble.getBoundingClientRect();
    this.left.set(Math.max(8, Math.min(at.left, innerWidth - size.width - 8)));
    this.top.set(at.bottom + size.height + 8 <= innerHeight ? at.bottom : Math.max(8, at.top - size.height));
  }
}

/** The side panel. Over everything, a window that is open included: what is typed there stays exactly as it is. */
@Component({
  selector: 'bd-help-panel',
  imports: [HelpText, Icon],
  template: `
    <dialog #dialog aria-label="Help" (cancel)="$event.preventDefault(); help.close()" (click)="onBackdrop($event)">
      <div class="body">
        <div class="head">
          @if (help.canGoBack()) { <button type="button" class="bd-btn bd-btn--quiet" (click)="help.back()"><bd-icon name="left" [size]="18" /> Back</button> }
          @else { <strong class="kind">Help</strong> }
          <button type="button" class="bd-btn" (click)="help.close()"><bd-icon name="close" [size]="18" /> Close help</button>
        </div>
        @if (help.problem(); as problem) {
          <div role="alert"><p>The help could not be loaded. {{ problem.message }}</p><button type="button" class="bd-btn bd-btn--main" (click)="help.load()">Try again</button></div>
        } @else if (!help.ready()) { <p role="status">Loading…</p> }
        @else {
          <h2 #title tabindex="-1">{{ shown().title }}</h2>
          @if (help.view()?.kind === 'topics') {
            <ul class="topics">@for (t of help.content()!.topics; track t.key) { <li><button type="button" class="bd-btn bd-btn--block" (click)="go(t.key)">{{ t.title }} <bd-icon name="right" [size]="18" /></button></li> }</ul>
          } @else {
            <bd-help-text [markdown]="shown().body" links="panel" [placesAsText]="overWindow" (topic)="go($event)" (left)="help.close()" />
            @if (help.hasTopics()) { <p class="all"><button type="button" class="bd-btn" (click)="help.go({ kind: 'topics' }); toTop()">All help topics</button></p> }
          }
        }
      </div>
    </dialog>
  `,
  styles: `
    dialog {
      position: fixed; inset: 0 0 0 auto; margin: 0; width: min(440px, 100vw); max-width: 100vw; height: 100dvh; max-height: none; padding: 0; border: 0;
      border-left: 1px solid var(--field-border); background: var(--card); color: var(--text); box-shadow: var(--shadow); overflow: auto; overscroll-behavior: contain;
    }
    dialog::backdrop { background: var(--overlay); }
    .body { display: grid; gap: var(--space-4); padding: 0 var(--space-5) var(--space-6); }
    .head { position: sticky; z-index: 1; top: 0; display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); margin: 0 calc(-1 * var(--space-5)); padding: calc(var(--space-2) + env(safe-area-inset-top)) var(--space-5) var(--space-2); background: var(--card); border-bottom: 1px solid var(--border); }
    h2 { font-size: 22px; }
    h2:focus-visible { outline: none; }
    .topics { display: grid; gap: var(--space-2); margin: 0; padding: 0; list-style: none; }
    .topics .bd-btn { justify-content: space-between; text-align: left; white-space: normal; }
    [role='alert'] { display: grid; gap: var(--space-3); justify-items: start; }
    @media (max-width: 599px) { .body { padding-inline: var(--space-4); } .head { margin-inline: calc(-1 * var(--space-4)); padding-inline: var(--space-4); } }
  `,
  host: { '(document:keydown.escape)': 'onEscape($event)' },
})
export class HelpPanel {
  protected readonly help = inject(HelpService);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  /** Something is open under it. Read once: nothing opens a window while this is in front. */
  protected readonly overWindow = layers.length > 0;

  protected readonly shown = computed(() => {
    const view = this.help.view();
    const content = this.help.content();
    if (!content || !view || view.kind === 'topics') return { title: 'All help topics', body: '' };
    if (view.kind === 'topic') return content.topic(view.key);
    const [title, ...body] = (content.screen(view.key) ?? '').split('\n');
    return { title, body: body.join('\n') };
  });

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

  protected go(topic: TopicKey): void {
    this.help.go({ kind: 'topic', key: topic });
    this.toTop();
  }

  protected toTop(): void {
    this.dialog().nativeElement.scrollTop = 0;
    setTimeout(() => this.dialog().nativeElement.querySelector<HTMLElement>('h2')?.focus());
  }

  protected onEscape(event: Event): void {
    if (!isFront(this) || event.defaultPrevented) return;
    event.preventDefault();
    this.help.close();
  }

  /** There is nothing to lose in it, so a press beside it closes it. */
  protected onBackdrop(event: MouseEvent): void {
    if (event.target === this.dialog().nativeElement && event.clientX < this.dialog().nativeElement.getBoundingClientRect().left) this.help.close();
  }
}
