import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { APP_NAME, AUTHOR, AUTHOR_TITLE, GITHUB_URL } from '../app-info';
import { AuthService } from '../core/auth.service';
import { DEMO_FULL, DemoService } from '../core/demo.service';
import { FormState } from '../core/form-state';
import { Problem, toProblem } from '../core/problem';
import { ThemeService } from '../core/theme.service';
import { safeReturnUrl } from '../core/url-filters';
import { PageTitle } from '../shared/help';
import { PasswordField, passwordHelp } from '../shared/password-field';
import { ThemePicker } from '../shared/theme-picker';
import { AUTH_STYLES } from './auth-pages';

const many = (n: number, one: string): string => `${n} ${one}${n === 1 ? '' : 's'}`;

/** "Look around", with what to say when it doesn't work. The same button is on three pages. */
@Component({
  selector: 'bd-look-around',
  template: `
    <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" (click)="start()">{{ busy() ? 'Preparing your demo…' : 'Look around' }}</button>
    @if (problem(); as p) {
      <div class="bd-card problem" role="alert"><p>{{ p.message }}</p>
        @if (p.code === full || p.status === 429) { <p>Until then you can see how it is made: <a [href]="github" target="_blank" rel="noopener noreferrer">the code on GitHub</a>.</p> }</div>
    }
  `,
  styles: `:host { display: contents; } .problem { order: 1; flex: none; width: 100%; display: grid; gap: var(--space-2); text-align: left; }`,
})
export class LookAround {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly github = GITHUB_URL;
  protected readonly full = DEMO_FULL;
  protected readonly busy = signal(false);
  protected readonly problem = signal<Problem | null>(null);

  protected async start(): Promise<void> {
    this.busy.set(true);
    this.problem.set(null);
    try {
      await this.auth.lookAround();
      await openToday(this.router);
    } catch (error) {
      this.problem.set(toProblem(error));
      this.busy.set(false);
    }
  }
}

/** "/" is another page now that somebody is signed in, so the router has to look again. */
const openToday = (router: Router, url = '/'): Promise<boolean> => router.navigateByUrl(url, { replaceUrl: true, onSameUrlNavigation: 'reload' });

/** What people see who come from a link: what it is, how it looks, and the way in. */
@Component({
  selector: 'bd-demo-first',
  imports: [LookAround, PageTitle, RouterLink, ThemePicker],
  template: `
    <header><p class="brand"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ app }}</p>
      <div class="tools"><a class="bd-btn bd-btn--quiet" routerLink="/sign-in">Sign in</a><bd-theme-picker /></div></header>
    <main>
      <section class="say">
        <bd-title help="demo">Know which customer needs you today</bd-title>
        <p class="what">{{ app }} is a simple customer manager for small businesses: you write what happened, and it tells you who to call or write next.</p>
        <div class="bd-actions ways"><bd-look-around /><a class="bd-btn" routerLink="/register">Create an account</a></div>
        <p class="bd-muted bd-small">Nothing to fill in. You get invented customers of your own to try everything, for {{ hours }}.</p>
      </section>
      <picture>
        <source media="(max-width: 699px)" [attr.srcset]="'demo/today-phone-' + look() + '.png'" width="780" height="1040" />
        <img [src]="'demo/today-' + look() + '.png'" alt="The Today page: a customer who replied this morning is first, then a task that is two days late." width="1600" height="1000" />
      </picture>
    </main>
    <footer>
      <p>Created by {{ author }}, {{ title }}</p>
      <p class="links"><a [href]="github" target="_blank" rel="noopener noreferrer">See the code on GitHub</a><a routerLink="/about-demo">About this demo</a></p>
    </footer>
  `,
  styles: `
    :host { display: grid; gap: var(--space-5); max-width: 1120px; margin: 0 auto; padding: 0 var(--space-4) var(--space-5); }
    header { display: flex; align-items: center; justify-content: space-between; min-height: 60px; }
    .brand { display: flex; align-items: center; gap: var(--space-2); font-size: 18px; font-weight: 700; }
    .tools { display: flex; align-items: center; }
    main { display: grid; gap: var(--space-6); min-width: 0; }
    .say { display: grid; gap: var(--space-4); justify-items: center; text-align: center; }
    .say bd-title { font-size: 1em; }
    .what { max-width: 46ch; font-size: 19px; }
    .ways { justify-content: center; }
    picture, img { min-width: 0; }
    main img { display: block; width: 100%; height: auto; border: 1px solid var(--border); border-radius: var(--radius); box-shadow: var(--shadow); }
    footer { display: grid; justify-items: center; gap: var(--space-1); text-align: center; }
    .links { display: flex; flex-wrap: wrap; justify-content: center; gap: 0 var(--space-5); }
    .links a { display: inline-flex; align-items: center; min-height: var(--tap); font-weight: 600; }
    @media (max-width: 699px) { main img { max-width: 390px; margin: 0 auto; } main { gap: var(--space-5); } .ways { flex-direction: column; flex-wrap: nowrap; align-items: stretch; width: 100%; } }
  `,
})
export class DemoFirstPage {
  private readonly theme = inject(ThemeService);
  protected readonly app = APP_NAME;
  protected readonly author = AUTHOR;
  protected readonly title = AUTHOR_TITLE;
  protected readonly github = GITHUB_URL;
  protected readonly hours = many(inject(DemoService).numbers!.lookAroundHours, 'hour');
  /** There is a light and a dark picture; the other two themes get the one that fits better. */
  protected readonly look = computed(() => (this.theme.theme() === 'light' ? 'light' : 'dark'));
}

@Component({
  selector: 'bd-demo-register',
  imports: [FormsModule, PageTitle, PasswordField, RouterLink, ThemePicker],
  template: `
    <main class="bd-card">
      <header><a class="brand" routerLink="/"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</a><bd-theme-picker /></header>
      <bd-title help="demo-register">Create an account</bd-title>
      <div class="note">
        <p><strong>This is a demo.</strong> Everything in it is deleted after {{ days }}.</p>
        <ul><li>Use a password you don't use anywhere else.</li><li>Don't enter real customers.</li><li>No email is sent, and your address is not checked.</li></ul>
      </div>
      <form class="bd-stack" (ngSubmit)="submit()" novalidate>
        <label class="bd-field"><span>Your name <span class="bd-req">(required)</span></span><input class="bd-input" name="name" autocomplete="name" [attr.aria-invalid]="!!form.errors()['name']" [(ngModel)]="name" />
          @if (form.errors()['name']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <label class="bd-field"><span>Business name <span class="bd-req">(required)</span></span><input class="bd-input" name="accountName" autocomplete="organization" [attr.aria-invalid]="!!form.errors()['accountName']" [(ngModel)]="accountName" />
          @if (form.errors()['accountName']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <label class="bd-field"><span>Email <span class="bd-req">(required)</span></span><input class="bd-input" type="email" name="email" autocomplete="username" [attr.aria-invalid]="!!form.errors()['email']" [(ngModel)]="email" />
          @if (form.errors()['email']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <bd-password autocomplete="new-password" [help]="help()" [error]="form.errors()['password']" [(value)]="password" />
        <fieldset><legend>Start with</legend>
          <label class="bd-check"><input type="radio" name="start" [value]="true" [(ngModel)]="withSampleData" /> <span>With sample data<span class="bd-muted bd-small more">Invented customers, deals and a team to try things with.</span></span></label>
          <label class="bd-check"><input type="radio" name="start" [value]="false" [(ngModel)]="withSampleData" /> <span>Empty<span class="bd-muted bd-small more">As on the first day in a real business.</span></span></label></fieldset>
        @if (form.error(); as message) {
          <div role="alert"><p class="bd-error">{{ message }}</p><p class="bd-small">You can also look at <a [href]="github" target="_blank" rel="noopener noreferrer">the code on GitHub</a>.</p></div>
        }
        <button type="submit" class="bd-btn bd-btn--main bd-btn--block" [disabled]="form.busy()">{{ form.busy() ? 'Creating…' : 'Create account' }}</button>
      </form>
      <a class="other" routerLink="/sign-in" queryParamsHandling="preserve">I already have an account</a>
    </main>
  `,
  styles: [AUTH_STYLES, `
    form { margin: var(--space-4) 0 var(--space-2); }
    .brand { min-height: var(--tap); color: var(--text); text-decoration: none; }
    .note { margin-top: var(--space-3); padding: var(--space-3); border: 1px solid var(--field-border); border-radius: var(--radius-control); }
    .note ul { margin-top: var(--space-1); padding-left: var(--space-5); list-style: disc; }
    fieldset { display: grid; min-width: 0; margin: 0; padding: 0; border: 0; } legend { padding: 0; font-size: 14px; font-weight: 600; }
    fieldset .bd-check { padding: var(--space-1) 0; } fieldset input { flex: none; } .more { display: block; font-weight: 500; }
  `],
})
export class DemoRegisterPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly returnUrl = input<string | undefined>();

  protected readonly appName = APP_NAME;
  protected readonly github = GITHUB_URL;
  protected readonly days = many(inject(DemoService).numbers!.accountDays, 'day');
  protected readonly name = signal('');
  protected readonly accountName = signal('');
  protected readonly email = signal('');
  protected readonly password = signal('');
  protected readonly withSampleData = signal(true);
  protected readonly form = new FormState();
  protected readonly help = signal(passwordHelp(0));

  constructor() {
    this.auth.registration().then((r) => this.help.set(passwordHelp(r.passwordMinLength)), () => undefined);
  }

  protected async submit(): Promise<void> {
    await this.form.run(async () => {
      await this.auth.registerInDemo({
        name: this.name(), accountName: this.accountName(), email: this.email().trim(), password: this.password(), withSampleData: this.withSampleData(),
      });
      await openToday(this.router, safeReturnUrl(this.returnUrl() ?? null));
    });
  }
}

/** The time of an account is over, or it is gone. */
@Component({
  selector: 'bd-demo-over',
  imports: [LookAround, PageTitle, RouterLink, ThemePicker],
  template: `
    <main class="bd-card">
      <header><a class="brand" routerLink="/"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</a><bd-theme-picker /></header>
      <bd-title help="demo-over">This demo is over</bd-title>
      <p>Thank you for trying {{ appName }}. The time of this account is over, and everything in it is deleted.</p>
      <p>You can start again whenever you like, with new invented customers.</p>
      <div class="bd-actions"><bd-look-around /><a class="bd-btn" routerLink="/register">Create an account</a></div>
      <a class="other" [href]="github" target="_blank" rel="noopener noreferrer">See the code on GitHub</a>
    </main>
  `,
  styles: [AUTH_STYLES, `main { display: grid; gap: var(--space-3); } header { margin: 0; } .brand { min-height: var(--tap); color: var(--text); text-decoration: none; } .other { justify-self: start; }`],
})
export class DemoOverPage {
  protected readonly appName = APP_NAME;
  protected readonly github = GITHUB_URL;
}

@Component({
  selector: 'bd-about-demo',
  imports: [PageTitle, RouterLink, ThemePicker],
  template: `
    <main class="bd-card">
      <header><a class="brand" routerLink="/"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</a><bd-theme-picker /></header>
      <bd-title help="about-demo">About this demo</bd-title>
      <section><h2>What is saved</h2>
        <p>Only what you type here: the name, business name and email you choose, a scrambled form of your password, and what you do in the app. To limit how many demos one address can start, the address you come from is counted for an hour. A small note in your browser keeps you signed in.</p></section>
      <section><h2>When it is deleted</h2>
        <p>“Look around” ends after {{ hours }}. An account you create ends after {{ days }}, together with everybody you invited. Then everything in it is deleted for good. Nobody can bring it back.</p></section>
      <section><h2>Who sees it</h2>
        <p>Other visitors never see what you write, only people you invite yourself. Still, don't enter real customers or anything private.</p></section>
      <section><h2>What is only pretend</h2>
        <p>No email leaves the demo. The AI shows a few prepared examples and reads nothing you write.</p></section>
      <section><h2>No warranty</h2>
        <p>The demo comes as it is, without warranty. It can be slow, change or stop at any time.</p></section>
      <div class="bd-actions"><a class="bd-btn bd-btn--main" routerLink="/">Back</a><a class="bd-btn" [href]="github" target="_blank" rel="noopener noreferrer">See the code on GitHub</a></div>
    </main>
  `,
  styles: [AUTH_STYLES, `main.bd-card { display: grid; gap: var(--space-4); width: min(640px, 100%); } header { margin: 0; } .brand { min-height: var(--tap); color: var(--text); text-decoration: none; } h2 { margin-bottom: var(--space-1); }`],
})
export class AboutDemoPage {
  private readonly numbers = inject(DemoService).numbers!;
  protected readonly appName = APP_NAME;
  protected readonly github = GITHUB_URL;
  protected readonly hours = many(this.numbers.lookAroundHours, 'hour');
  protected readonly days = many(this.numbers.accountDays, 'day');
}
