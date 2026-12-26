import { Component, inject, input, linkedSignal, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ConfirmService } from '../core/confirm.service';
import { FormState } from '../core/form-state';
import { live } from '../core/live';
import { CHANNELS, Channel, MessageTemplate, labelOf } from '../core/models';
import { ToastService } from '../core/toast.service';
import { ProblemCard, Skeletons } from './bits';
import { Hint } from './help';
import { Icon } from './icon';
import { Modal } from './modal';

/** Shown where templates are needed and there are none. */
@Component({
  selector: 'bd-starter-templates',
  template: `
    <p>You have no templates yet. Start with four short ones: a first email, two follow-ups and a LinkedIn message. You can change them later in Settings.</p>
    <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" (click)="add()">Add starter templates</button>
  `,
  styles: `:host { display: grid; gap: var(--space-3); justify-items: start; }`,
})
export class StarterTemplates {
  private readonly api = inject(Api);
  private readonly toasts = inject(ToastService);
  readonly added = output<void>();
  protected readonly busy = signal(false);

  protected async add(): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.addStarterTemplates();
      this.toasts.show('Starter templates added.');
      this.added.emit();
    } catch (error) {
      this.toasts.failed(error);
    } finally {
      this.busy.set(false);
    }
  }
}

@Component({
  selector: 'bd-template-form',
  imports: [FormsModule, Hint, Modal],
  template: `
    <bd-modal #window [heading]="template() ? 'Change template' : 'New template'" help="template-form" (closed)="closed.emit()">
      <form class="bd-stack" (ngSubmit)="save()" novalidate>
        <div class="bd-form-grid">
          <label class="bd-field"><span>Name <span class="bd-req">(required)</span></span>
            <input class="bd-input" name="name" [attr.maxlength]="limits.nameMaxLength" [attr.aria-invalid]="!!form.errors()['name']" [(ngModel)]="name" />
            @if (form.errors()['name']; as m) { <span class="bd-error">{{ m }}</span> }</label>
          <label class="bd-field"><span>For</span>
            <select class="bd-input" name="channel" [(ngModel)]="channel">@for (c of channels; track c.value) { <option [ngValue]="c.value">{{ c.label }}</option> }</select></label>
        </div>
        @if (channel() === email) {
          <label class="bd-field"><span>Subject <span class="bd-req">(required)</span></span>
            <input class="bd-input" name="subject" [attr.maxlength]="limits.subjectMaxLength" [attr.aria-invalid]="!!form.errors()['subject']" [(ngModel)]="subject" />
            @if (form.errors()['subject']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        }
        <label class="bd-field"><span>Message <span class="bd-req">(required)</span></span>
          <textarea class="bd-input" name="body" rows="9" aria-describedby="placeholders" [attr.maxlength]="limits.bodyMaxLength" [attr.aria-invalid]="!!form.errors()['body']" [(ngModel)]="body"></textarea>
          @if (form.errors()['body']; as m) { <span class="bd-error">{{ m }}</span> }</label>
        <p class="bd-muted bd-small bd-break" id="placeholders">These are filled in for you: {{ filledIn }}. {{ observation }} is what you noticed about them, in your own words.
          @if (channel() === email) { The app adds your postal address and the opt-out sentence by itself. }</p>
        <div><span class="bd-with-hint"><label class="bd-check"><input type="checkbox" name="useAsWritten" aria-describedby="as-written-help" [(ngModel)]="useAsWritten" /> Use exactly as written</label><bd-hint about="as-written" /></span>
          <p class="bd-muted bd-small" id="as-written-help">The AI never rewrites it. You can still change one message by hand before it goes out.</p></div>
        <div class="bd-dialog__foot">
          @if (form.error(); as message) { <p class="bd-error" role="alert">{{ message }}</p> }
          <div class="bd-actions bd-actions--end">
            <button type="button" class="bd-btn" (click)="window.askToClose()">Cancel</button>
            <button type="submit" class="bd-btn bd-btn--main" [disabled]="form.busy()">Save template</button>
          </div>
        </div>
      </form>
    </bd-modal>
  `,
})
class TemplateForm {
  private readonly api = inject(Api);
  private readonly toasts = inject(ToastService);
  /** Null: a new one. */
  readonly template = input.required<MessageTemplate | null>();
  readonly closed = output<void>();

  protected readonly form = new FormState();
  protected readonly limits = inject(AccountService).settings()!.limits.templates;
  protected readonly observation = '{Observation}';
  protected readonly filledIn = this.limits.placeholders.filter((p) => p !== this.observation).join(', ');
  protected readonly channels = CHANNELS;
  protected readonly email = Channel.Email;
  protected readonly name = linkedSignal(() => this.template()?.name ?? '');
  protected readonly channel = linkedSignal<Channel>(() => this.template()?.channel ?? Channel.Email);
  protected readonly subject = linkedSignal(() => this.template()?.subject ?? '');
  protected readonly body = linkedSignal(() => this.template()?.body ?? '');

  protected readonly useAsWritten = linkedSignal(() => this.template()?.useAsWritten ?? false);

  protected async save(): Promise<void> {
    const isEmail = this.channel() === Channel.Email;
    const errors: Record<string, string> = {};
    if (!this.name().trim()) errors['name'] = 'Write a name for it.';
    if (isEmail && !this.subject().trim()) errors['subject'] = 'Write the subject.';
    if (!this.body().trim()) errors['body'] = 'Write the message.';
    if (Object.keys(errors).length) return this.form.refuse(errors);

    const fields = { name: this.name(), channel: this.channel(), subject: isEmail ? this.subject() : null, body: this.body(), useAsWritten: this.useAsWritten() };
    const saved = await this.form.run(() => {
      const known = this.template();
      return known ? this.api.updateTemplate(known.id, fields) : this.api.createTemplate(fields);
    });
    if (!saved) return;
    this.toasts.show('Template saved.');
    this.closed.emit();
  }
}

/** Settings → Message templates. */
@Component({
  selector: 'bd-templates',
  imports: [Icon, ProblemCard, Skeletons, StarterTemplates, TemplateForm],
  template: `
    @if (list.data(); as page) {
      <ul class="bd-divided">
        @for (t of page.items; track t.id) {
          <li>
            <div class="what"><p><strong class="bd-break">{{ t.name }}</strong> <span class="bd-chip bd-chip--plain">{{ channel(t.channel) }}</span></p>
              <p class="bd-muted bd-small bd-break">{{ t.subject ?? t.body }}</p>
              @if (t.useAsWritten) { <p class="bd-muted bd-small">Used exactly as written.</p> }
              @if (t.hasOwnFooter) { <p class="bd-small own">This one has its own address or opt-out sentence. The app now adds these by itself. You can delete them here.</p> }</div>
            <div class="bd-actions">
              <button type="button" class="bd-btn" [attr.aria-label]="'Edit: ' + t.name" (click)="editing.set(t)">Edit</button>
              <button type="button" class="bd-btn bd-btn--icon" [attr.aria-label]="'Delete: ' + t.name" (click)="remove(t)"><bd-icon name="trash" [size]="18" /></button>
            </div>
          </li>
        } @empty { <li><bd-starter-templates /></li> }
      </ul>
      <div class="bd-actions"><button type="button" class="bd-btn" (click)="editing.set('new')"><bd-icon name="plus" [size]="18" /> New template</button></div>
    } @else if (list.problem(); as problem) { <bd-problem [problem]="problem" (retry)="list.reload()" /> }
    @else { <bd-skeletons [count]="1" /> }
    @if (editing(); as open) { <bd-template-form [template]="open === 'new' ? null : open" (closed)="editing.set(null)" /> }
  `,
  styles: `
    :host { display: grid; gap: var(--space-3); }
    li { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: var(--space-2) var(--space-3); padding: var(--space-3) 0; }
    .what { flex: 1 1 220px; min-width: 0; }
    .bd-chip { margin-left: var(--space-2); }
    .own { margin-top: var(--space-2); padding: var(--space-2) var(--space-3); border: 1px solid var(--field-border); border-radius: var(--radius-control); }
  `,
})
export class TemplatesCard {
  private readonly api = inject(Api);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  protected readonly list = live(() => 'templates', () => this.api.templates());
  readonly editing = signal<MessageTemplate | 'new' | null>(null);
  protected channel = (value: number): string => labelOf(CHANNELS, value);

  protected async remove(template: MessageTemplate): Promise<void> {
    if (!(await this.confirm.ask({ title: 'Delete this template?', text: template.name, yes: 'Delete' }))) return;
    try {
      await this.api.deleteTemplate(template.id);
      this.toasts.show('Template deleted.');
    } catch (error) {
      this.toasts.failed(error);
    }
  }
}
