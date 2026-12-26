import { DOCUMENT, Injectable, computed, effect, inject, signal } from '@angular/core';
import { Browser } from './browser';

export const THEMES = [
  { id: 'light', label: 'Light' },
  { id: 'dark', label: 'Dark' },
  { id: 'ocean', label: 'Ocean' },
  { id: 'sunset', label: 'Sunset' },
] as const;
export type Theme = (typeof THEMES)[number]['id'];
/** 'device': light or dark, whichever the device is set to, also when that changes while the app is open. */
export type ThemeChoice = Theme | 'device';

export const THEME_CHOICES: readonly { id: ThemeChoice; label: string }[] = [{ id: 'device', label: 'Match my device' }, ...THEMES];

// Both are also read by index.html before the first paint.
const THEME_KEY = 'bd-theme';
const CONTRAST_KEY = 'bd-contrast';

@Injectable({ providedIn: 'root' })
export class ThemeService {
  private readonly document = inject(DOCUMENT);
  private readonly browser = inject(Browser);
  private readonly deviceDark = signal(false);

  readonly choice = signal<ThemeChoice>(THEMES.find((t) => t.id === this.browser.read(THEME_KEY))?.id ?? 'device');
  readonly highContrast = signal(this.browser.read(CONTRAST_KEY) === 'high');
  readonly theme = computed<Theme>(() => {
    const choice = this.choice();
    return choice === 'device' ? (this.deviceDark() ? 'dark' : 'light') : choice;
  });

  constructor() {
    const device = this.document.defaultView?.matchMedia?.('(prefers-color-scheme: dark)');
    if (device) {
      this.deviceDark.set(device.matches);
      device.addEventListener('change', (e) => this.deviceDark.set(e.matches));
    }
    effect(() => this.apply(this.theme(), this.highContrast()));
  }

  choose(choice: ThemeChoice): void {
    this.choice.set(choice);
    this.browser.write(THEME_KEY, choice === 'device' ? null : choice);
  }

  setHighContrast(on: boolean): void {
    this.highContrast.set(on);
    this.browser.write(CONTRAST_KEY, on ? 'high' : null);
  }

  private apply(theme: Theme, highContrast: boolean): void {
    const root = this.document.documentElement;
    root.dataset['theme'] = theme;
    if (highContrast) root.dataset['contrast'] = 'high';
    else delete root.dataset['contrast'];
    const background = getComputedStyle(root).getPropertyValue('--bg').trim();
    if (background) this.document.querySelector('meta[name="theme-color"]')?.setAttribute('content', background);
  }
}
