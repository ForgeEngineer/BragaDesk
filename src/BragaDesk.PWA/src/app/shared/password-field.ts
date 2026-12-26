import { Component, input, model, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';

let count = 0;

@Component({
  selector: 'bd-password',
  imports: [FormsModule],
  template: `
    <label [for]="id">{{ label() }} <span class="bd-req">{{ required() ? '(required)' : '(optional)' }}</span></label>
    <div class="pass">
      <input class="bd-input" [id]="id" [type]="shown() ? 'text' : 'password'" [name]="autocomplete()" [autocomplete]="autocomplete()"
        [attr.aria-describedby]="id + '-help'" [attr.aria-invalid]="!!error()" [(ngModel)]="value" [ngModelOptions]="{ standalone: true }" />
      <button type="button" class="bd-btn" [attr.aria-label]="(shown() ? 'Hide: ' : 'Show: ') + label()" (click)="shown.set(!shown())">{{ shown() ? 'Hide' : 'Show' }}</button>
    </div>
    <div [id]="id + '-help'">
      @if (help(); as text) { <span class="bd-muted bd-small">{{ text }}</span> }
      @if (error(); as message) { <span class="bd-error">{{ message }}</span> }
    </div>
  `,
  styles: `.pass { display: flex; gap: var(--space-2); }  [id] > span { display: block; }`,
  host: { class: 'bd-field' },
})
export class PasswordField {
  readonly label = input('Password');
  readonly autocomplete = input<'current-password' | 'new-password'>('current-password');
  readonly required = input(true);
  readonly help = input('');
  readonly error = input<string | undefined>();
  readonly value = model('');
  protected readonly id = `password-${++count}`;
  protected readonly shown = signal(false);
}

/** The server's own rule, in words. */
export const passwordHelp = (minLength: number): string =>
  `${minLength ? `At least ${minLength} characters, with` : 'With'} upper and lower case letters, a number and a symbol.`;
