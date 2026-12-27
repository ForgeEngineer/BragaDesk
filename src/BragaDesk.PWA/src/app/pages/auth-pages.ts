import { Component, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { APP_NAME } from '../app-info';
import { AuthService } from '../core/auth.service';
import { FormState } from '../core/form-state';
import { safeReturnUrl } from '../core/url-filters';
import { PageTitle } from '../shared/help';
import { PasswordField, passwordHelp } from '../shared/password-field';
import { ThemePicker } from '../shared/theme-picker';

/** The card in the middle of the page, for everything before the sign-in. */
export const AUTH_STYLES = `
  :host { display: grid; place-items: center; min-height: 100dvh; padding: var(--space-4); }
  .bd-card { width: min(420px, 100%); padding: var(--space-5); }
  .brand { display: flex; align-items: center; gap: var(--space-2); font-weight: 700; }
  header { display: flex; align-items: center; justify-content: space-between; margin-bottom: var(--space-3); }
  .other { display: inline-flex; align-items: center; min-height: var(--tap); font-weight: 600; }
`;

@Component({
  selector: 'bd-sign-in',
  imports: [FormsModule, PageTitle, PasswordField, RouterLink, ThemePicker],
  template: `
    <main class="bd-card">
      <header><p class="brand"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</p><bd-theme-picker /></header>
      <bd-title help="sign-in">Sign in</bd-title>
      <form class="bd-stack" (ngSubmit)="submit()" novalidate>
        <label class="bd-field"><span>Email <span class="bd-req">(required)</span></span><input class="bd-input" type="email" name="email" autocomplete="username" [(ngModel)]="email" /></label>
        <bd-password [(value)]="password" />
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <button type="submit" class="bd-btn bd-btn--main bd-btn--block" [disabled]="form.busy()">{{ form.busy() ? 'Signing in…' : 'Sign in' }}</button>
      </form>
      @if (canRegister()) { <a class="other" routerLink="/register" queryParamsHandling="preserve">Create an account</a> }
    </main>
  `,
  styles: [AUTH_STYLES, `form { margin: var(--space-4) 0 var(--space-2); }`],
})
export class SignInPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly returnUrl = input<string | undefined>();

  protected readonly appName = APP_NAME;
  protected readonly email = signal('');
  protected readonly password = signal('');
  protected readonly form = new FormState();
  protected readonly canRegister = signal(false);

  constructor() {
    this.auth.registration().then((r) => this.canRegister.set(r.isOpen), () => undefined);
  }

  protected async submit(): Promise<void> {
    if (!this.email().trim() || !this.password()) return this.form.error.set('Write your email and password.');
    await this.form.run(async () => {
      await this.auth.signIn(this.email().trim(), this.password());
      await this.router.navigateByUrl(safeReturnUrl(this.returnUrl() ?? null), { replaceUrl: true });
    });
  }
}

@Component({
  selector: 'bd-register',
  imports: [FormsModule, PageTitle, PasswordField, RouterLink, ThemePicker],
  template: `
    <main class="bd-card">
      <header><p class="brand"><img src="icons/icon.svg" alt="" width="32" height="32" /> {{ appName }}</p><bd-theme-picker /></header>
      <bd-title help="register">Create an account</bd-title>
      <form class="bd-stack" (ngSubmit)="submit()" novalidate>
        <label class="bd-field"><span>Your name <span class="bd-req">(required)</span></span><input class="bd-input" name="name" autocomplete="name" [attr.aria-invalid]="!!form.errors()['name']" [(ngModel)]="name" />
          @if (form.errors()['name']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <label class="bd-field"><span>Business name <span class="bd-req">(required)</span></span><input class="bd-input" name="accountName" autocomplete="organization" [attr.aria-invalid]="!!form.errors()['accountName']" [(ngModel)]="accountName" />
          @if (form.errors()['accountName']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <label class="bd-field"><span>Email <span class="bd-req">(required)</span></span><input class="bd-input" type="email" name="email" autocomplete="username" [attr.aria-invalid]="!!form.errors()['email']" [(ngModel)]="email" />
          @if (form.errors()['email']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <bd-password autocomplete="new-password" [help]="help()" [error]="form.errors()['password']" [(value)]="password" />
        @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
        <button type="submit" class="bd-btn bd-btn--main bd-btn--block" [disabled]="form.busy()">{{ form.busy() ? 'Creating…' : 'Create account' }}</button>
      </form>
      <a class="other" routerLink="/sign-in" queryParamsHandling="preserve">I already have an account</a>
    </main>
  `,
  styles: [AUTH_STYLES, `form { margin: var(--space-4) 0 var(--space-2); }`],
})
export class RegisterPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  readonly returnUrl = input<string | undefined>();

  protected readonly appName = APP_NAME;
  protected readonly name = signal('');
  protected readonly accountName = signal('');
  protected readonly email = signal('');
  protected readonly password = signal('');
  protected readonly form = new FormState();
  protected readonly help = signal(passwordHelp(0));

  constructor() {
    this.auth.registration().then((r) => this.help.set(passwordHelp(r.passwordMinLength)), () => undefined);
  }

  protected async submit(): Promise<void> {
    await this.form.run(async () => {
      await this.auth.register({ name: this.name(), accountName: this.accountName(), email: this.email().trim(), password: this.password() });
      await this.router.navigateByUrl(safeReturnUrl(this.returnUrl() ?? null), { replaceUrl: true });
    });
  }
}
