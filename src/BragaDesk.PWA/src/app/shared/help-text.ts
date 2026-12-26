import { Component, computed, inject, input, output } from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { RouterLink } from '@angular/router';
import { HelpService } from '../core/help.service';
import { TopicKey, isTopic } from '../help/keys';
import { Inline, parseBlocks } from '../help/markdown';

/** A help text on screen, with this user's own numbers. Built from its parts, never as HTML. */
@Component({
  selector: 'bd-help-text',
  imports: [NgTemplateOutlet, RouterLink],
  template: `
    @for (block of blocks(); track $index) {
      @switch (block.kind) {
        @case ('heading') { <h3><ng-container [ngTemplateOutlet]="line" [ngTemplateOutletContext]="{ $implicit: block.text }" /></h3> }
        @case ('paragraph') { <p [class.alone]="isLink(block.text)"><ng-container [ngTemplateOutlet]="line" [ngTemplateOutletContext]="{ $implicit: block.text }" /></p> }
        @case ('list') { <ul>@for (item of block.items; track $index) { <li><ng-container [ngTemplateOutlet]="line" [ngTemplateOutletContext]="{ $implicit: item }" /></li> }</ul> }
        @case ('steps') { <ol>@for (item of block.items; track $index) { <li><ng-container [ngTemplateOutlet]="line" [ngTemplateOutletContext]="{ $implicit: item }" /></li> }</ol> }
      }
    }
    <ng-template #line let-parts>@for (part of asParts(parts); track $index) {@if (topicOf(part); as key) {@if (links() === 'panel') {<button type="button" class="link" (click)="topic.emit(key)">{{ part.text }}</button>} @else {<a [routerLink]="'/help/' + key">{{ part.text }}</a>}} @else if (part.href && !placesAsText()) {<a [routerLink]="placeOf(part)" [fragment]="fragmentOf(part)" (click)="left.emit()">{{ part.text }}</a>} @else if (part.strong) {<strong>{{ part.text }}</strong>} @else {{{ part.text }}}}</ng-template>
  `,
  styles: `
    :host { display: grid; gap: var(--space-3); min-width: 0; overflow-wrap: anywhere; }
    h3 { font-size: 17px; }
    :host > h3:not(:first-child) { margin-top: var(--space-2); }
    ul, ol { display: grid; gap: var(--space-2); margin: 0; padding-left: 24px; }
    ul { list-style: disc; }
    ol { list-style: decimal; }
    .link { display: inline; padding: 0; border: 0; background: none; color: var(--accent); font: inherit; text-align: left; text-decoration: underline; cursor: pointer; }
    .alone a, .alone .link { display: inline-flex; align-items: center; min-height: var(--tap); }
    .alone { margin: calc(-1 * var(--space-2)) 0; }
  `,
})
export class HelpText {
  private readonly help = inject(HelpService);
  readonly markdown = input.required<string>();
  /** Where a link to another page of the help goes: to that page, or to the same place in the side panel. */
  readonly links = input<'page' | 'panel'>('page');
  /** Links to places in the app become plain words: leaving would lose what is being typed in the window behind. */
  readonly placesAsText = input(false);
  readonly topic = output<TopicKey>();
  readonly left = output<void>();

  protected readonly blocks = computed(() => parseBlocks(this.help.filled(this.markdown())));
  /** Nothing but a link: then it is a thing to press, with room for a finger. */
  protected isLink = (parts: readonly Inline[]): boolean => parts.length === 1 && !!parts[0].href;
  protected asParts = (parts: unknown): Inline[] => parts as Inline[];
  protected topicOf(part: Inline): TopicKey | null {
    const key = part.href?.startsWith('help:') ? part.href.slice(5) : null;
    return isTopic(key) ? key : null;
  }
  protected placeOf = (part: Inline): string => part.href!.split('#')[0];
  protected fragmentOf = (part: Inline): string | undefined => part.href!.split('#')[1];
}
