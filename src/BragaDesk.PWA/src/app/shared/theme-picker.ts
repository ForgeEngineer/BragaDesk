import { Component, inject } from '@angular/core';
import { THEME_CHOICES, ThemeService } from '../core/theme.service';
import { Icon } from './icon';
import { Menu } from './menu';

/** The colors and the high contrast switch: in the header menu and in Settings. */
@Component({
  selector: 'bd-theme-options',
  imports: [Icon],
  template: `
    <div class="bd-choice" role="group" aria-label="Colors">
      @for (c of choices; track c.id) {
        <button type="button" class="bd-btn" [attr.aria-pressed]="theme.choice() === c.id" (click)="theme.choose(c.id)">{{ c.label }}@if (theme.choice() === c.id) { <bd-icon name="check" [size]="18" /> }</button>
      }
    </div>
    <label class="bd-check"><input type="checkbox" [checked]="theme.highContrast()" (change)="theme.setHighContrast(!theme.highContrast())" /> High contrast</label>
  `,
  styles: `
    :host { display: grid; gap: var(--space-3); justify-items: start; }
    :host(.stacked) { gap: 0; justify-items: stretch; }
    :host(.stacked) .bd-choice { display: grid; gap: 2px; padding-bottom: var(--space-1); border-bottom: 1px solid var(--border); }
    :host(.stacked) .bd-btn { justify-content: space-between; }
    :host(.stacked) .bd-check { padding: 0 var(--space-4); }
  `,
})
export class ThemeOptions {
  protected readonly theme = inject(ThemeService);
  protected readonly choices = THEME_CHOICES;
}

@Component({
  selector: 'bd-theme-picker',
  imports: [Menu, ThemeOptions],
  template: `<bd-menu label="Colors and contrast" icon="palette"><bd-theme-options class="stacked" (click)="$event.stopPropagation()" /></bd-menu>`,
})
export class ThemePicker {}
