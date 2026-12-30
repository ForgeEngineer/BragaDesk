import { Component, ElementRef, afterNextRender, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { AiService } from '../core/ai.service';
import { Api } from '../core/api';
import { AuthService } from '../core/auth.service';
import { DemoService } from '../core/demo.service';
import { live } from '../core/live';
import { FormState } from '../core/form-state';
import { AiState, SettingsChange } from '../core/models';
import { formatMoney, parseMoney } from '../core/money';
import { addressGaps, listGaps, zipIn } from '../core/postal-address';
import { ToastService } from '../core/toast.service';
import { EmailForm } from '../shared/email-form';
import { TagChips, TagFilter } from '../shared/tag-filter';
import { TemplatesCard } from '../shared/templates';
import { PasswordField, passwordHelp } from '../shared/password-field';
import { Hint, PageTitle } from '../shared/help';
import { ThemeOptions } from '../shared/theme-picker';

const US_ZONES = [
  { id: 'America/New_York', label: 'Eastern (New York)' },
  { id: 'America/Chicago', label: 'Central (Chicago)' },
  { id: 'America/Denver', label: 'Mountain (Denver)' },
  { id: 'America/Phoenix', label: 'Arizona (Phoenix)' },
  { id: 'America/Los_Angeles', label: 'Pacific (Los Angeles)' },
  { id: 'America/Anchorage', label: 'Alaska (Anchorage)' },
  { id: 'Pacific/Honolulu', label: 'Hawaii (Honolulu)' },
];

@Component({
  selector: 'bd-account-form',
  imports: [FormsModule, Hint, TagChips, TagFilter],
  template: `
    @if (!account.isManager()) { <p class="bd-muted">Only a manager can change these.</p> }
    <form class="bd-stack" (ngSubmit)="save()" novalidate>
      <fieldset [disabled]="!account.isManager()">
        <legend class="sr-only">Account</legend>
        <div class="bd-form-grid">
          <label class="bd-field"><span>Business name <span class="bd-req">(required)</span></span>
            <input class="bd-input" name="accountName" autocomplete="organization" [attr.maxlength]="limits.accountNameMaxLength" [attr.aria-invalid]="!!form.errors()['accountName']" [(ngModel)]="values.accountName" />
            @if (form.errors()['accountName']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <label class="bd-field"><span>Time zone</span>
            <select class="bd-input" name="timeZoneId" [attr.aria-invalid]="!!form.errors()['timeZoneId']" [(ngModel)]="values.timeZoneId">
              <optgroup label="United States">@for (z of usZones; track z.id) { <option [value]="z.id">{{ z.label }}</option> }</optgroup>
              <optgroup label="All time zones">@for (z of otherZones; track z) { <option [value]="z">{{ z.replaceAll('_', ' ') }}</option> }</optgroup>
            </select>
            @if (form.errors()['timeZoneId']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          @for (n of numbers; track n.name) {
            <div class="bd-field"><span class="bd-label"><label [for]="n.name">{{ n.label }} <span class="bd-req">(required)</span></label><bd-hint [about]="n.hint" /></span>
              <input class="bd-input" [id]="n.name" type="number" step="1" [name]="n.name" [min]="limits[n.name].min" [max]="limits[n.name].max" [attr.aria-invalid]="!!form.errors()[n.name]" [(ngModel)]="values[n.name]" />
              <span class="bd-muted bd-small">{{ n.help }} From {{ limits[n.name].min }} to {{ limits[n.name].max }}.</span>
              @if (form.errors()[n.name]; as m) { <span class="bd-error">{{ m }}</span> }</div>
          }
        </div>
        <div class="bd-stack more">
          <div class="bd-field" role="group" aria-labelledby="focus-tags"><span class="bd-label"><strong id="focus-tags">Focus tags for new people</strong><bd-hint about="focus-tags" /></span>
            <span class="bd-muted bd-small">Suggest only companies with at least one of these. None chosen: anyone.</span>
            <bd-tag-chips [chosen]="focusTags()" (tagsChosen)="focusTags.set($event)" />
            <bd-tag-filter label="Add a focus tag" none="Choose a tag" [chosen]="focusTags()" [known]="tags.data() ?? []" (tagsChosen)="focusTags.set($event)" />
            @if (form.errors()['focusTags']; as m) { <span class="bd-error">{{ m }}</span> }</div>
          <div class="bd-field"><span class="bd-label"><label for="startingPlace">Where you start from</label><bd-hint about="starting-place" /></span>
            <input class="bd-input" id="startingPlace" name="startingPlace" autocomplete="off" placeholder="ZIP code, or city and state" [attr.maxlength]="limits.startingPlaceMaxLength" [attr.aria-invalid]="!!form.errors()['startingPlace']" [(ngModel)]="values.startingPlace" />
            <span class="bd-muted bd-small">A ZIP code, or a city and state. The app counts the miles to your customers from here.</span>
            @if (suggestedZip(); as zip) { <button type="button" class="bd-btn suggest" (click)="values.startingPlace = zip">Use {{ zip }} from your postal address</button> }
            @if (form.errors()['startingPlace']; as m) { <span class="bd-error">{{ m }}</span> }</div>
          <div class="bd-field"><span class="bd-label"><label for="newContactsNearestFirst">Order of the new people on Today</label><bd-hint about="new-people-order" /></span>
            <select class="bd-input" id="newContactsNearestFirst" name="newContactsNearestFirst" [(ngModel)]="values.newContactsNearestFirst">
              <option [ngValue]="false">As now (best to contact first)</option><option [ngValue]="true">Nearest first</option>
            </select>
            @if (values.newContactsNearestFirst && !values.startingPlace.trim()) { <span class="bd-small">Fill in “Where you start from” too. Without it the order stays as now.</span> }</div>
          <label class="bd-field"><span>What we do</span>
            <textarea class="bd-input" name="whatWeDo" rows="4" [attr.maxlength]="limits.whatWeDoMaxLength" [attr.aria-invalid]="!!form.errors()['whatWeDo']" [(ngModel)]="values.whatWeDo"></textarea>
            <span class="bd-muted bd-small">One paragraph. It goes where a template says {{ tokens.whatWeDo }}, exactly as you write it here.</span>
            @if (form.errors()['whatWeDo']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <label class="bd-field"><span>Website</span>
            <input class="bd-input" name="website" inputmode="url" autocomplete="url" placeholder="example.com" [attr.maxlength]="limits.websiteMaxLength" [attr.aria-invalid]="!!form.errors()['website']" [(ngModel)]="values.website" />
            <span class="bd-muted bd-small">Where a template says {{ tokens.website }}. Left out when this is empty.</span>
            @if (form.errors()['website']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <label class="bd-field"><span>Postal address</span>
            <textarea class="bd-input" name="postalAddress" rows="3" autocomplete="street-address" [attr.maxlength]="limits.postalAddressMaxLength" [attr.aria-invalid]="!!form.errors()['postalAddress']" [(ngModel)]="values.postalAddress"></textarea>
            <span class="bd-muted bd-small">The app adds it under your emails until the person replies. No email can go out without it.</span>
            <span role="status">@if (gaps(values.postalAddress); as missing) { <span class="bd-urgent bd-small">This address seems to have no {{ missing }}. An email to a customer needs a complete one. You can save it anyway.</span> }</span>
            @if (form.errors()['postalAddress']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <label class="bd-field"><span>Opt-out sentence</span>
            <textarea class="bd-input" name="optOutSentence" rows="2" [attr.maxlength]="limits.optOutSentenceMaxLength" [attr.aria-invalid]="!!form.errors()['optOutSentence']" [(ngModel)]="optOutSentence"></textarea>
            <span class="bd-muted bd-small">Added under the address. Leave it empty to go back to the standard one.</span>
            @if (form.errors()['optOutSentence']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        </div>
      </fieldset>
      @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
      @if (account.isManager()) { <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save account</button> }
    </form>
  `,
  styles: `form { justify-items: start; } fieldset { width: 100%; min-width: 0; margin: 0; padding: 0; border: 0; } .more { margin-top: var(--space-4); } .suggest { justify-self: start; max-width: 100%; white-space: normal; }`,
})
export class AccountForm {
  private readonly api = inject(Api);
  private readonly toasts = inject(ToastService);
  protected readonly account = inject(AccountService);
  protected readonly form = new FormState();

  // The shell shows pages only once the settings are there.
  private readonly current = this.account.settings()!;
  protected readonly limits = this.current.limits;
  protected readonly values = {
    accountName: this.current.accountName,
    timeZoneId: this.current.timeZoneId,
    followUpCadenceDays: this.current.followUpCadenceDays,
    followUpMaxAttempts: this.current.followUpMaxAttempts,
    staleDealDays: this.current.staleDealDays,
    dailyNewContacts: this.current.dailyNewContacts,
    focusTags: this.current.focusTags,
    postalAddress: this.current.postalAddress ?? '',
    whatWeDo: this.current.whatWeDo ?? '',
    website: this.current.website ?? '',
    startingPlace: this.current.startingPlace ?? '',
    newContactsNearestFirst: this.current.newContactsNearestFirst,
  };
  /** Only offered: nothing is saved before "Save account". */
  protected suggestedZip(): string {
    const zip = zipIn(this.values.postalAddress);
    return zip === this.values.startingPlace.trim() ? '' : zip;
  }
  protected gaps = (address: string): string => listGaps(addressGaps(address));
  protected readonly optOutSentence = signal(this.current.optOutSentence);
  protected readonly tokens = { whatWeDo: '{WhatWeDo}', website: '{Website}' };
  protected readonly focusTags = signal(this.current.focusTags);
  protected readonly tags = live(() => 'company tags', () => this.api.companyTags());
  protected readonly numbers = [
    { name: 'followUpCadenceDays', label: 'Days until a follow-up', help: 'How long after you contact someone to remind you.', hint: 'follow-up-days' },
    { name: 'followUpMaxAttempts', label: 'Follow-ups without a reply', help: 'After this many, stop reminding you.', hint: 'tries' },
    { name: 'staleDealDays', label: 'Days until a deal is quiet', help: 'An open deal with nothing new for this long needs a look.', hint: 'quiet-deal' },
    { name: 'dailyNewContacts', label: 'New people a day', help: 'Companies you never contacted that Today suggests. 0 turns this off.', hint: 'new-people' },
  ] as const;
  protected readonly usZones = US_ZONES;
  protected readonly otherZones = [...new Set([...Intl.supportedValuesOf('timeZone'), this.current.timeZoneId])]
    .filter((z) => !US_ZONES.some((us) => us.id === z)).sort();

  protected async save(): Promise<void> {
    const errors: Record<string, string> = this.values.accountName.trim() ? {} : { accountName: 'Write the business name.' };
    for (const { name } of this.numbers) {
      const { min, max } = this.limits[name];
      const value = this.values[name];
      if (!Number.isInteger(value) || value < min || value > max) errors[name] = `Write a whole number from ${min} to ${max}.`;
    }
    if (Object.keys(errors).length) return this.form.refuse(errors);
    const saved = await this.form.run(async () => {
      await this.api.saveSettings({ ...this.values, focusTags: this.focusTags(), optOutSentence: this.optOutSentence() });
      await this.account.load(); // the name in the menu, "today" and the next follow-up follow at once
    });
    if (!saved) return;
    this.optOutSentence.set(this.account.settings()!.optOutSentence); // empty became the standard one
    this.toasts.show('Account saved.');
  }
}

const cents = (usd: number): string => formatMoney(Math.round(usd * 100) / 100);

@Component({
  selector: 'bd-ai-form',
  imports: [FormsModule, Hint],
  template: `
    @if (!account.isManager()) { <p class="bd-muted">Only a manager can change these.</p> }
    @if (demo.isOn) {
      <p class="bd-break"><strong>Demo: the AI is a prepared example.</strong> “What happened?” knows three sentences and their answers, and a draft is a text that was written before. Nothing you type is sent to an AI.</p>
      <p class="bd-muted bd-small">In the real app you turn the AI on here, and choose the most it may cost in a day and in a month.</p>
    }
    @else if (ai.status(); as s) {
      @if (s.state !== states.On && s.state !== states.Off) { <p role="status"><strong>{{ s.message }}</strong></p> }
      <p class="bd-break">Used this month: <strong>{{ used(s.usedThisMonthUsd) }}</strong> of {{ money(s.monthlyCapUsd) }}. Today: <strong>{{ used(s.usedTodayUsd) }}</strong> of {{ money(s.dailyCapUsd) }}.</p>
      @if (ai.warning(); as text) { <p class="bd-urgent" role="status">{{ text }}</p> }
    }
    <form class="bd-stack" (ngSubmit)="save()" novalidate>
      <fieldset [disabled]="!account.isManager()">
        <legend class="sr-only">AI</legend>
        <div class="bd-stack">
          @if (!demo.isOn) {
          <div><label class="bd-check"><input type="checkbox" name="aiEnabled" [(ngModel)]="values.aiEnabled" /> Use AI</label>
            <p class="bd-muted bd-small">What you write in “What happened?” and what a draft needs is sent to Anthropic, the maker of the AI. Your contact list, tags and import notes are never sent.</p></div>
          <div class="bd-form-grid">
            @for (c of caps; track c.name) {
              <div class="bd-field"><span class="bd-label"><label [for]="c.name">{{ c.label }} <span class="bd-req">(required)</span></label><bd-hint about="ai-caps" /></span>
                <input class="bd-input" [id]="c.name" inputmode="decimal" autocomplete="off" [name]="c.name" [attr.aria-invalid]="!!form.errors()[c.name]" [(ngModel)]="values[c.name]" />
                <span class="bd-muted bd-small">In dollars, up to {{ money(limits[c.name].max) }}. The AI stops there; everything else goes on.</span>
                @if (form.errors()[c.name]; as m) { <span class="bd-error">{{ m }}</span> }</div>
            }
          </div>
          }
          <label class="bd-field"><span>About my work</span>
            <textarea class="bd-input" name="aboutMyWork" rows="4" [attr.maxlength]="limits.aboutMyWorkMaxLength" [attr.aria-invalid]="!!form.errors()['aboutMyWork']" [(ngModel)]="values.aboutMyWork"></textarea>
            <span class="bd-muted bd-small">What you do, in plain words. Drafts say nothing about your work that isn't here.</span>
            @if (form.errors()['aboutMyWork']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <div class="bd-field"><span class="bd-label"><label for="never-words">Words to never use</label><bd-hint about="never-words" /></span>
            <textarea class="bd-input" id="never-words" name="neverUseWords" rows="4" [attr.aria-invalid]="!!form.errors()['neverUseWords']" [(ngModel)]="values.neverUseWords"></textarea>
            <span class="bd-muted bd-small">One on each line. An AI draft with one of them is not used, and before any other message goes out you are asked.</span>
            @if (form.errors()['neverUseWords']; as m) { <span class="bd-error">{{ m }}</span> }</div>
        </div>
      </fieldset>
      @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
      @if (account.isManager()) { <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save AI settings</button> }
    </form>
  `,
  styles: `:host { display: grid; gap: var(--space-3); } form { justify-items: start; } fieldset { width: 100%; min-width: 0; margin: 0; padding: 0; border: 0; }`,
})
export class AiForm {
  private readonly api = inject(Api);
  private readonly toasts = inject(ToastService);
  protected readonly account = inject(AccountService);
  protected readonly ai = inject(AiService);
  protected readonly demo = inject(DemoService);
  protected readonly form = new FormState();
  protected readonly states = AiState;
  protected readonly money = formatMoney;
  /** Never "$0" for something that did cost. */
  protected used = (usd: number): string => (usd > 0 && usd < 0.01 ? 'less than 1 cent' : cents(usd));

  private readonly current = this.account.settings()!;
  protected readonly limits = this.current.limits;
  protected readonly caps = [{ name: 'aiDailyCapUsd', label: 'Most to spend in a day' }, { name: 'aiMonthlyCapUsd', label: 'Most to spend in a month' }] as const;
  protected readonly values = {
    aiEnabled: this.current.aiEnabled,
    aiDailyCapUsd: String(this.current.aiDailyCapUsd),
    aiMonthlyCapUsd: String(this.current.aiMonthlyCapUsd),
    aboutMyWork: this.current.aboutMyWork ?? '',
    neverUseWords: this.current.neverUseWords.join('\n'),
  };

  constructor() {
    void this.ai.load();
  }

  protected async save(): Promise<void> {
    const errors: Record<string, string> = {};
    const amounts = { aiDailyCapUsd: 0, aiMonthlyCapUsd: 0 };
    for (const { name } of this.caps) {
      const value = parseMoney(this.values[name]);
      if (value === null || value === undefined || value > this.limits[name].max) errors[name] = `Write an amount from 0 to ${this.limits[name].max}.`;
      else amounts[name] = value;
    }
    if (Object.keys(errors).length) return this.form.refuse(errors);
    // The account's own fields go along as they are now: the Account card may have changed them a moment ago.
    const { timeZoneId, followUpCadenceDays, followUpMaxAttempts, staleDealDays } = this.account.settings()!;
    const change: SettingsChange = {
      timeZoneId, followUpCadenceDays, followUpMaxAttempts, staleDealDays, ...amounts,
      aiEnabled: this.values.aiEnabled,
      aboutMyWork: this.values.aboutMyWork,
      neverUseWords: this.values.neverUseWords.split('\n').map((w) => w.trim()).filter(Boolean),
    };
    const saved = await this.form.run(async () => {
      this.account.settings.set(await this.api.saveSettings(change));
      await this.ai.load();
    });
    if (saved) this.toasts.show('AI settings saved.');
  }
}

@Component({
  selector: 'bd-profile-form',
  imports: [FormsModule],
  template: `
    <form class="bd-stack" (ngSubmit)="save()" novalidate>
      <label class="bd-field"><span>Your name <span class="bd-req">(required)</span></span>
        <input class="bd-input" name="name" autocomplete="name" [attr.aria-invalid]="!!form.errors()['name']" [(ngModel)]="name" />
        @if (form.errors()['name']; as m) { <span class="bd-error">{{ m }}</span> }</label>
      @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
      <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save name</button>
    </form>
  `,
  styles: `form { justify-items: start; } .bd-field { width: min(420px, 100%); }`,
})
export class ProfileForm {
  private readonly api = inject(Api);
  private readonly account = inject(AccountService);
  private readonly toasts = inject(ToastService);
  protected readonly form = new FormState();
  protected readonly name = signal(this.account.me()!.name);

  protected async save(): Promise<void> {
    if (!this.name().trim()) return this.form.refuse({ name: 'Write your name.' });
    const saved = await this.form.run(async () => this.account.me.set(await this.api.saveMyName(this.name())));
    if (saved) this.toasts.show('Name saved.');
  }
}

@Component({
  selector: 'bd-password-form',
  imports: [FormsModule, PasswordField],
  template: `
    <form class="bd-stack" (ngSubmit)="save()" novalidate>
      <h3>Change password</h3>
      <p class="bd-muted">You stay signed in here. Everywhere else you are signed out.</p>
      <label class="bd-field"><span>Email</span><input class="bd-input" type="email" name="email" autocomplete="username" readonly [value]="account.me()!.email" /></label>
      <bd-password label="Current password" [error]="form.errors()['currentPassword']" [(value)]="current" />
      <bd-password label="New password" autocomplete="new-password" [help]="help()" [error]="form.errors()['newPassword']" [(value)]="next" />
      @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
      <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Change password</button>
    </form>
  `,
  styles: `form { justify-items: start; } .bd-field { width: min(420px, 100%); } h3 { font-size: 16px; } input[readonly] { background: var(--hover); }`,
})
export class PasswordForm {
  private readonly auth = inject(AuthService);
  private readonly toasts = inject(ToastService);
  protected readonly account = inject(AccountService);
  protected readonly form = new FormState();
  protected readonly current = signal('');
  protected readonly next = signal('');
  protected readonly help = signal(passwordHelp(0));

  constructor() {
    this.auth.registration().then((r) => this.help.set(passwordHelp(r.passwordMinLength)), () => undefined);
  }

  protected async save(): Promise<void> {
    if (!this.current()) return this.form.refuse({ currentPassword: 'Write your current password.' });
    if (!this.next()) return this.form.refuse({ newPassword: 'Write the new password.' });
    if (!(await this.form.run(() => this.auth.changePassword(this.current(), this.next())))) return;
    this.current.set('');
    this.next.set('');
    this.toasts.show('Password changed. Your other sessions are signed out.');
  }
}

/** From the user menu, not the main menu. */
@Component({
  selector: 'bd-settings',
  imports: [AccountForm, AiForm, EmailForm, PageTitle, PasswordForm, ProfileForm, RouterLink, TemplatesCard, ThemeOptions],
  template: `
    <div class="bd-stack">
      <bd-title help="settings">Settings</bd-title>
      <section class="bd-card" aria-labelledby="s-account"><h2 tabindex="-1" id="s-account">Account</h2><bd-account-form /></section>
      <section id="email" class="bd-card" aria-labelledby="s-email"><h2 tabindex="-1" id="s-email">Email</h2><bd-email-form /></section>
      <section id="ai" class="bd-card" aria-labelledby="s-ai"><h2 tabindex="-1" id="s-ai">AI</h2><bd-ai-form /></section>
      <section id="templates" class="bd-card" aria-labelledby="s-templates"><h2 tabindex="-1" id="s-templates">Message templates</h2><bd-templates /></section>
      <div><a class="bd-btn" routerLink="/team">Open Team</a></div>
      <section class="bd-card" aria-labelledby="s-profile"><h2 tabindex="-1" id="s-profile">Profile</h2><bd-profile-form /><hr />
        @if (account.me()?.demo?.canSignInAgain === false) { <p class="bd-muted">You are only looking around, so there is no password here. To have one, sign out and create an account.</p> }
        @else { <bd-password-form /> }</section>
      <section id="look" class="bd-card" aria-labelledby="s-look"><h2 tabindex="-1" id="s-look">Appearance</h2><p class="bd-muted">Remembered on this device.</p><bd-theme-options /></section>
    </div>
  `,
  styles: `
    .bd-stack { max-width: 860px; }
    section { display: grid; gap: var(--space-4); scroll-margin-top: calc(72px + var(--demo-line, 0px)); }
    h2:focus-visible { outline: none; }
    hr { width: 100%; margin: 0; border: 0; border-top: 1px solid var(--border); }
  `,
})
export class SettingsPage {
  protected readonly account = inject(AccountService);

  constructor() {
    // "/settings#postalAddress": the field a message was missing.
    const host = inject<ElementRef<HTMLElement>>(ElementRef).nativeElement;
    const wanted = inject(ActivatedRoute).snapshot.fragment;
    if (!wanted) return;
    // "/settings#email": a whole section. What is above it is still loading and pushes it down, so it is followed for a moment.
    afterNextRender(() => {
      const section = host.querySelector<HTMLElement>(`section#${CSS.escape(wanted)}`);
      const field = section ? null : host.querySelector<HTMLElement>(`[name="${CSS.escape(wanted)}"]`);
      const show = () => (field ? field.scrollIntoView({ block: 'center' }) : section?.scrollIntoView({ block: 'start' }));
      (field ?? section?.querySelector('h2'))?.focus({ preventScroll: true });
      show();
      const grows = new ResizeObserver(show);
      grows.observe(host);
      const stop = () => grows.disconnect();
      setTimeout(stop, 2000);
      for (const act of ['wheel', 'touchstart', 'keydown', 'pointerdown']) host.addEventListener(act, stop, { once: true, passive: true });
    });
  }
}
