import { Component, Directive, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { APP_NAME } from '../app-info';
import { AuthService } from '../core/auth.service';
import { FormState } from '../core/form-state';
import { OpenInvite, OpenReset, ROLE_LABELS } from '../core/models';
import { Problem, toProblem } from '../core/problem';
import { Skeletons } from '../shared/bits';
import { PageTitle } from '../shared/help';
import { PasswordField, passwordHelp } from '../shared/password-field';
import { ThemePicker } from '../shared/theme-picker';
import { AUTH_STYLES } from './auth-pages';

/** A link a manager made: "/join#…" or "/reset#…". What is after the # stays in the browser and goes out only inside a request. */
@Directive()
abstract class LinkPage<T> {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly fragment = toSignal(inject(ActivatedRoute).fragment);

  protected readonly appName = APP_NAME;
  protected readonly token = computed(() => this.fragment() ?? '');
  protected readonly opened = signal<T | null>(null);
  protected readonly problem = signal<Problem | null>(null);
  protected readonly password = signal('');
  protected readonly help = signal(passwordHelp(0));
  protected readonly form = new FormState();
  /** Somebody is signed in in this browser: the link is for another person, or for them after signing out. */
  protected readonly occupied = computed(() => this.auth.state() === 'signedIn' && !this.finished());
  private readonly finished = signal(false);
  private run = 0;

  protected abstract ask(token: string): Promise<T>;

  constructor() {
    this.auth.registration().then((r) => this.help.set(passwordHelp(r.passwordMinLength)), () => undefined);
    effect(() => {
      this.token(); // another link in the same tab
      untracked(() => void this.open());
    });
  }

  protected async open(): Promise<void> {
    const mine = ++this.run;
    this.opened.set(null);
    this.problem.set(null);
    await this.auth.start();
    if (this.auth.state() === 'signedIn') return;
    try {
      const opened = await this.ask(this.token());
      if (mine === this.run) this.opened.set(opened);
    } catch (error) {
      if (mine === this.run) this.problem.set(toProblem(error));
    }
  }

  /** Signs in and goes to Today. The link is used up then, so it doesn't stay in the history either. */
  protected async finish(action: () => Promise<void>): Promise<void> {
    await this.form.run(async () => {
      try {
        await action();
      } catch (error) {
        const problem = toProblem(error);
        if (problem.status !== 404) throw error;
        this.opened.set(null); // used or cancelled a moment ago
        this.problem.set(problem);
        return;
      }
      this.finished.set(true);
      await this.router.navigateByUrl('/', { replaceUrl: true });
    });
  }
}

/** What both pages show instead of their form. */
@Component({
  selector: 'bd-link-state',
  imports: [RouterLink, Skeletons],
  template: `
    @if (occupied()) {
      <p>Somebody is signed in here already. Sign out first, then this link opens.</p>
      <div class="bd-actions"><button type="button" class="bd-btn bd-btn--main" (click)="auth.signOut(null)">Sign out and open the link</button><a class="bd-btn" routerLink="/">Go to Today</a></div>
    } @else if (problem(); as p) {
      <p role="alert">{{ p.message }}</p>
      <div class="bd-actions">@if (p.status !== 404) { <button type="button" class="bd-btn bd-btn--main" (click)="retry.emit()">Try again</button> }<a class="bd-btn" routerLink="/sign-in">Go to sign-in</a></div>
    } @else { <bd-skeletons [count]="1" /> }
  `,
  styles: `:host { display: grid; gap: var(--space-4); margin-top: var(--space-3); }`,
})
export class LinkState {
  protected readonly auth = inject(AuthService);
  readonly occupied = input.required<boolean>();
  readonly problem = input.required<Problem | null>();
  readonly retry = output<void>();
}

@Component({
  selector: 'bd-join',
  imports: [FormsModule, LinkState, PageTitle, PasswordField, RouterLink, ThemePicker],
  template: `
    <main class="bd-card">
      <header><p class="brand"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</p><bd-theme-picker /></header>
      <bd-title help="join">Join the team</bd-title>
      @if (!occupied() && opened(); as invite) {
        <p class="bd-break about">@if (invite.invitedBy) { {{ invite.invitedBy }} invited you to work at } @else { You are invited to work at } <strong>{{ invite.accountName }}</strong>, as a {{ role(invite) }}.</p>
        @if (invite.emailTaken) {
          <p class="bd-break taken" role="alert">There is a user with the email {{ invite.email }} already, and one email belongs to one business. Ask for an invite to another email address.</p>
          <div class="bd-actions"><a class="bd-btn" routerLink="/sign-in">Go to sign-in</a></div>
        } @else {
          <form class="bd-stack" (ngSubmit)="submit()" novalidate>
            <label class="bd-field"><span>Email</span><input class="bd-input" type="email" name="email" autocomplete="username" readonly [value]="invite.email" />
              <span class="bd-muted bd-small">You will sign in with it.</span></label>
            <label class="bd-field"><span>Your name <span class="bd-req">(required)</span></span><input class="bd-input" name="name" autocomplete="name" [attr.aria-invalid]="!!form.errors()['name']" [(ngModel)]="name" />
              @if (form.errors()['name']; as m) { <span class="bd-error">{{ m }}</span> }</label>
            <bd-password autocomplete="new-password" [help]="help()" [error]="form.errors()['password']" [(value)]="password" />
            @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
            <button type="submit" class="bd-btn bd-btn--main bd-btn--block" [disabled]="form.busy()">{{ form.busy() ? 'Joining…' : 'Join' }}</button>
          </form>
        }
      } @else { <bd-link-state [occupied]="occupied()" [problem]="problem()" (retry)="open()" /> }
    </main>
  `,
  styles: [AUTH_STYLES, `form { margin-top: var(--space-4); } .about { margin-top: var(--space-3); } .taken { margin: var(--space-3) 0 var(--space-4); } input[readonly] { background: var(--hover); }`],
})
export class JoinPage extends LinkPage<OpenInvite> {
  protected readonly name = signal('');
  protected ask = (token: string): Promise<OpenInvite> => this.auth.openInvite(token);
  protected role = (invite: OpenInvite): string => ROLE_LABELS[invite.role].toLowerCase();

  protected async submit(): Promise<void> {
    if (!this.name().trim()) return this.form.refuse({ name: 'Write your name.' });
    if (!this.password()) return this.form.refuse({ password: 'Choose a password.' });
    await this.finish(() => this.auth.join(this.token(), this.name(), this.password()));
  }
}

@Component({
  selector: 'bd-reset',
  imports: [FormsModule, LinkState, PageTitle, PasswordField, ThemePicker],
  template: `
    <main class="bd-card">
      <header><p class="brand"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</p><bd-theme-picker /></header>
      <bd-title help="reset">Choose a new password</bd-title>
      @if (!occupied() && opened(); as who) {
        <p class="bd-break about">Hello, {{ who.name }}. Your old password stops working, and you are signed out everywhere else.</p>
        <form class="bd-stack" (ngSubmit)="submit()" novalidate>
          <label class="bd-field"><span>Email</span><input class="bd-input" type="email" name="email" autocomplete="username" readonly [value]="who.email" /></label>
          <bd-password label="New password" autocomplete="new-password" [help]="help()" [error]="form.errors()['password']" [(value)]="password" />
          @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
          <button type="submit" class="bd-btn bd-btn--main bd-btn--block" [disabled]="form.busy()">{{ form.busy() ? 'Saving…' : 'Save and sign in' }}</button>
        </form>
      } @else { <bd-link-state [occupied]="occupied()" [problem]="problem()" (retry)="open()" /> }
    </main>
  `,
  styles: [AUTH_STYLES, `form { margin-top: var(--space-4); } .about { margin-top: var(--space-3); } input[readonly] { background: var(--hover); }`],
})
export class ResetPage extends LinkPage<OpenReset> {
  protected ask = (token: string): Promise<OpenReset> => this.auth.openReset(token);

  protected async submit(): Promise<void> {
    if (!this.password()) return this.form.refuse({ password: 'Choose a password.' });
    await this.finish(() => this.auth.resetPassword(this.token(), this.password()));
  }
}
