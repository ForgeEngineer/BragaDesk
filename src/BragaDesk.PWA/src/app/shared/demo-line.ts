import { Component, DestroyRef, ElementRef, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { AuthService } from '../core/auth.service';
import { DemoService } from '../core/demo.service';

/**
 * The thin line on every page of the demo. It takes its own place at the top and stays there; whatever else is fixed to the
 * top starts below it, by --demo-line, which is as high as the line really is.
 */
@Component({
  selector: 'bd-demo-line',
  imports: [RouterLink],
  template: `<p><strong>Demo.</strong> Don't enter real customers. Everything is deleted {{ when() }}. <a routerLink="/about-demo">About this demo</a></p>`,
  styles: `
    :host { position: sticky; top: 0; z-index: 8; display: block; padding: calc(6px + env(safe-area-inset-top)) var(--space-4) 6px; background: var(--accent-soft); color: var(--text); border-bottom: 1px solid var(--border); font-size: 14px; line-height: 1.45; text-align: center; }
    a { display: inline-block; padding: 12px 0; margin: -12px 0; color: inherit; font-weight: 600; }
  `,
  host: { role: 'note', 'aria-label': 'About this demo' },
})
export class DemoLine {
  private readonly auth = inject(AuthService);
  private readonly account = inject(AccountService);
  private readonly days = inject(DemoService).numbers!.accountDays;

  protected readonly when = computed(() => {
    const ends = this.auth.state() === 'signedIn' ? this.account.me()?.demo?.endsUtc : null;
    return ends ? `on ${new Date(ends).toLocaleDateString('en-US', { month: 'long', day: 'numeric', timeZone: this.account.timeZone() })}` : `after ${this.days} days at most`;
  });

  constructor() {
    const [line, root] = [inject<ElementRef<HTMLElement>>(ElementRef).nativeElement, document.documentElement];
    const measure = new ResizeObserver(() => root.style.setProperty('--demo-line', `${line.offsetHeight}px`));
    measure.observe(line);
    inject(DestroyRef).onDestroy(() => {
      measure.disconnect();
      root.style.removeProperty('--demo-line');
    });
  }
}
