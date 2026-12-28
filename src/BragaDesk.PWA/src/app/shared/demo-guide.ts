import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { CaptureService } from '../core/capture.service';
import { WelcomeService } from '../core/welcome.service';

/** On Today, for somebody who looks at the invented customers. It takes the place of "Getting started", and closes the same way. */
@Component({
  selector: 'bd-demo-guide',
  imports: [RouterLink],
  template: `
    <section class="bd-card" aria-labelledby="demo-guide">
      <div class="bd-card__head"><h2 id="demo-guide">Three things to try</h2><button type="button" class="bd-btn bd-btn--quiet" (click)="welcome.hideGettingStarted()">Close</button></div>
      <ol>
        <li><a class="link" href="/#first" (click)="first($event)">See who needs you today</a><p class="bd-muted bd-small">The most important customer is at the top, with the reason and what to do.</p></li>
        <li><a class="link" href="/#capture" (click)="write($event)">Write what happened</a><p class="bd-muted bd-small">Choose an example. Out of one sentence come a call, a task and a deal.</p></li>
        <li><a class="link" routerLink="/team">See what the team did</a><p class="bd-muted bd-small">Ana and Ben work here too. Nobody calls the same customer twice.</p></li>
      </ol>
    </section>
  `,
  styles: `
    ol { display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 230px), 1fr)); gap: var(--space-1) var(--space-5); margin: 0; padding: 0; list-style: none; counter-reset: step; }
    li { counter-increment: step; }
    .link { display: inline-flex; align-items: center; gap: var(--space-2); min-height: var(--tap); font-weight: 700; }
    .link::before { content: counter(step); display: grid; place-items: center; width: 26px; height: 26px; border-radius: 50%; background: var(--accent); color: var(--on-accent); font-size: 14px; }
  `,
})
export class DemoGuide {
  private readonly capture = inject(CaptureService);
  protected readonly welcome = inject(WelcomeService);

  /** "Do this first", further down on this very page. */
  protected first(event: Event): void {
    event.preventDefault();
    const title = document.getElementById('first');
    if (!title) return;
    title.tabIndex = -1;
    title.focus({ preventScroll: true });
    title.scrollIntoView({ block: 'start', behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
  }

  protected write(event: Event): void {
    event.preventDefault();
    this.capture.open();
  }
}
