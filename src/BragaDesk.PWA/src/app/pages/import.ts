import { Component, ElementRef, Injector, Signal, afterNextRender, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AccountService } from '../core/account.service';
import { Api } from '../core/api';
import { ImportField, ImportFileInfo, ImportReport, ImportRow } from '../core/models';
import { Problem, toProblem } from '../core/problem';
import { REASONS, chosenColumns, listRows, many } from '../core/import';
import { Skeletons } from '../shared/bits';
import { Hint, PageTitle } from '../shared/help';
import { Icon } from '../shared/icon';

/** What a column can become. The numbers are the API's. */
const FIELDS: { group: string; options: { value: ImportField; label: string }[] }[] = [
  { group: 'The company', options: [
    { value: 1, label: 'Company' }, { value: 2, label: 'Website' }, { value: 3, label: 'City' }, { value: 4, label: 'State' }, { value: 16, label: 'ZIP code' },
    { value: 5, label: 'Industry' }, { value: 6, label: 'Email' }, { value: 7, label: 'Phone' },
  ] },
  { group: 'A person there', options: [
    { value: 8, label: 'Person name' }, { value: 9, label: 'Title' }, { value: 10, label: 'Person email' },
    { value: 11, label: 'Person phone' }, { value: 12, label: 'LinkedIn' },
  ] },
  { group: 'Anything else', options: [{ value: 13, label: 'Tag' }, { value: 14, label: 'Note' }, { value: 15, label: "Don't import" }] },
];

/** One chosen file and what was decided about it. */
class ListFile {
  readonly info = signal<ImportFileInfo | null>(null);
  readonly report = signal<ImportReport | null>(null);
  readonly problem = signal<Problem | null>(null);
  readonly saved = signal(false);
  readonly busy = signal(false);
  fields: Record<number, ImportField> = {};
  sheet = '';
  tag = '';

  constructor(readonly name: string, public content: File) {}

  choices = (): { sheet: string; mapping: string; extraTag: string } => ({ sheet: this.sheet, mapping: JSON.stringify(chosenColumns(this.info()!, this.fields)), extraTag: this.tag.trim() });
}

/** Rows that were skipped or have errors: the first few, and the rest on request. */
@Component({
  selector: 'bd-import-rows',
  template: `
    <h3>{{ title() }} ({{ rows().length.toLocaleString('en-US') }})</h3>
    <ul class="bd-small">
      @for (r of shown(); track r.row) { <li class="bd-break"><strong>Row {{ r.row }}</strong>@if (r.company) {: {{ r.company }}}. <span class="bd-muted">{{ r.message }}</span></li> }
    </ul>
    @if (rows().length > shown().length) { <button type="button" class="bd-btn bd-btn--quiet more" (click)="all.set(true)">Show all {{ rows().length.toLocaleString('en-US') }}</button> }
  `,
  styles: `h3 { font-size: 16px; margin-bottom: var(--space-1); } ul { display: grid; gap: var(--space-1); padding-left: 20px; list-style: disc; } .more { margin-left: calc(-1 * var(--space-3)); }`,
})
export class ImportRows {
  readonly title = input.required<string>();
  readonly rows = input.required<ImportRow[]>();
  protected readonly all = signal(false);
  protected readonly shown = computed(() => (this.all() ? this.rows() : this.rows().slice(0, 5)));
}

/** What an import will do, or did. */
@Component({
  selector: 'bd-import-result',
  imports: [ImportRows],
  template: `
    @let t = report().totals;
    <p class="total"><strong>{{ many(t.companies, 'company', 'companies') }}</strong> and <strong>{{ many(t.people, 'person', 'people') }}</strong> {{ done() ? (t.companies + t.people === 1 ? 'was' : 'were') : 'will be' }} added.</p>
    @if (examples(); as names) { <p class="bd-muted bd-break">{{ names }}</p> }
    <p>{{ t.skipped ? many(t.skipped, 'row', 'rows') : 'No rows' }} skipped, {{ t.errors ? many(t.errors, 'row', 'rows') : 'none' }} with errors.</p>
    @for (group of groups(); track group.title) { <bd-import-rows [title]="group.title" [rows]="group.rows" /> }
    @if (t.errors) {
      <div class="errors"><p class="bd-small">Rows with errors are left out. Download them, fix them in Excel, and import that file.</p>
        <button type="button" class="bd-btn" (click)="download.emit()">Download the rows with errors</button></div>
    }
  `,
  styles: `:host { display: grid; gap: var(--space-3); min-width: 0; } .total { font-size: 18px; } .errors { display: grid; gap: var(--space-2); justify-items: start; }`,
})
export class ImportResult {
  readonly report = input.required<ImportReport>();
  readonly done = input(false);
  readonly download = output<void>();
  protected readonly many = many;
  protected readonly groups = computed(() => REASONS.map((r) => ({ title: r.title, rows: this.report().rows.filter((row) => row.reason === r.reason) })).filter((g) => g.rows.length));
  protected readonly examples = computed(() => listRows(this.report().rows));
}

/** /companies/import: choose files, say what each column is, look at what would happen, and only then save. */
@Component({
  selector: 'bd-import',
  imports: [FormsModule, Hint, Icon, ImportResult, PageTitle, RouterLink, Skeletons],
  template: `
    <div class="bd-stack page">
      <p><a class="bd-btn bd-btn--quiet back" routerLink="/companies"><bd-icon name="left" [size]="18" /> Companies</a></p>
      <bd-title help="import">Import companies</bd-title>
      @if (!account.isManager()) { <p class="bd-card">Only a manager can import a list. Give them your file, or add companies one by one with <strong>New company</strong>.</p> } @else {
      <h2 #heading tabindex="-1">{{ headings[step()] }}</h2>

      @switch (step()) {
        @case ('choose') {
          <section class="bd-card drop" aria-label="Your files" [class.over]="over()" (dragover)="over.set(true)" (dragleave)="over.set(false)">
            <bd-icon name="note" [size]="32" />
            <p>Bring in the list you already have, from Excel or another program.</p>
            <button type="button" class="bd-btn bd-btn--main" (click)="pick.click()">Choose files</button>
            <p class="bd-muted">Or drop them here. One or several, .xlsx or .csv.</p>
            <input #pick type="file" name="files" accept=".xlsx,.csv" multiple hidden (change)="chosen(pick)" />
          </section>
          <div class="bd-card tips">
            <ul>
              <li>The first line has the names of the columns, in your own words.</li>
              <li>Every other line is one company.</li>
              @if (limits(); as l) { <li>A file has at most {{ l['importRows'].toLocaleString('en-US') }} lines and {{ l['importMegabytes'] }} MB.</li> }
              <li>Nothing is saved until you have seen what will happen.</li>
            </ul>
            <p>Not sure how it should look? Try it with invented companies.</p>
            <a class="bd-btn" href="help/import-example.xlsx" download="import-example.xlsx">Download an example file</a>
          </div>
        }

        @case ('match') {
          <p>We guessed what each column is. Change what is wrong. One column must be <strong>Company</strong>.</p>
          @for (f of files(); track f) {
            <section class="bd-card file" [attr.aria-label]="f.name">
              <div class="head"><h3 class="bd-break">{{ f.name }}</h3><button type="button" class="bd-btn bd-btn--quiet" [attr.aria-label]="'Remove ' + f.name" (click)="remove(f)">Remove</button></div>
              @if (f.info(); as info) {
                @if (info.sheets.length > 1) {
                  <label class="bd-field sheet"><span>Sheet</span>
                    <select class="bd-input" [name]="'sheet'" [(ngModel)]="f.sheet" (ngModelChange)="inspect(f)">@for (s of info.sheets; track s) { <option [ngValue]="s">{{ s }}</option> }</select></label>
                  @if (isAll(f.sheet)) { <p class="bd-small bd-muted">We chose “{{ f.sheet }}” because a sheet with that name usually has the rows of all the others.</p> }
                  @else { <p class="bd-small bd-muted">Only one sheet is imported at a time. To import another one, choose the same file again later.</p> }
                }
                @if (info.columns.length) {
                  <ul class="columns" aria-label="Columns">
                    @for (c of info.columns; track c.index) {
                      <li><label>
                        <span class="name bd-break">{{ c.name }}</span>
                        <span class="example bd-small bd-muted bd-break">{{ c.example ? 'Example: ' + c.example : 'No values' }}</span>
                        <select class="bd-input" [name]="'column-' + c.index" [class.off]="f.fields[c.index] === 15" [(ngModel)]="f.fields[c.index]" (ngModelChange)="f.problem.set(null)">
                          @for (g of fields; track g.group) { <optgroup [label]="g.group">@for (o of g.options; track o.value) { <option [ngValue]="o.value">{{ o.label }}</option> }</optgroup> }
                        </select></label></li>
                    }
                  </ul>
                  <p class="bd-small bd-muted">First and last name in two columns? Choose Person name for both. They are put together.</p>
                  <div class="bd-field tag"><span class="bd-label"><label [attr.for]="'tag-' + $index">Tag for every company in this file</label><bd-hint about="tags" /></span>
                    <input class="bd-input" [id]="'tag-' + $index" [name]="'tag'" autocomplete="off" maxlength="50" placeholder="For example: spring fair" [(ngModel)]="f.tag" /></div>
                } @else { <p>This sheet is empty.</p> }
              } @else if (!f.problem()) { <bd-skeletons [count]="2" /> }
              @if (f.problem(); as problem) { <p class="bd-error" role="alert">{{ problem.message }}</p> }
            </section>
          }
          <div class="bd-actions">
            <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" (click)="check()">Check the list</button>
            <button type="button" class="bd-btn" (click)="restart()">Choose other files</button>
          </div>
        }

        @case ('check') {
          <p>Nothing is saved yet. This is what will happen.@if (files().length > 1) { A company that is in more than one file is added once. }</p>
          @for (f of files(); track f) {
            <section class="bd-card file" [attr.aria-label]="f.name"><h3 class="bd-break">{{ f.name }}</h3><bd-import-result [report]="f.report()!" (download)="download(f)" />
              @if (f.problem(); as problem) { <p class="bd-error" role="alert">{{ problem.message }}</p> }</section>
          }
          <div class="bd-actions">
            @if (toAdd()) { <button type="button" class="bd-btn bd-btn--main" [disabled]="busy()" (click)="save()">{{ busy() ? 'Importing…' : 'Import' }}</button> }
            <button type="button" class="bd-btn" [disabled]="busy()" (click)="go('match')">Back to the columns</button>
          </div>
          @if (!toAdd()) { <p>There is nothing new to import.</p> }
        }

        @case ('done') {
          @for (f of files(); track f) {
            <section class="bd-card file" [attr.aria-label]="f.name"><h3 class="bd-break">{{ f.name }}</h3>
              @if (f.saved()) { <bd-import-result [report]="f.report()!" [done]="true" (download)="download(f)" /> }
              @if (f.problem(); as problem) {
                <p class="bd-error" role="alert">{{ problem.message }}</p>
                @if (!f.saved()) { <p>You can safely try again. Companies that are already in your list are skipped.</p><button type="button" class="bd-btn" [disabled]="busy()" (click)="save()">Try again</button> }
              }
            </section>
          }
          <div class="bd-actions">
            @if (added(); as when) { <button type="button" class="bd-btn bd-btn--main" (click)="see(when)">See the new companies</button> }
            <button type="button" class="bd-btn" [disabled]="busy()" (click)="restart()">Import another list</button>
          </div>
        }
      } }
    </div>
  `,
  styles: `
    .page { max-width: 860px; }
    .back { margin-left: calc(-1 * var(--space-3)); }
    h2 { font-size: 20px; outline: none; }
    h3 { font-size: 17px; min-width: 0; }
    .drop { display: grid; gap: var(--space-3); justify-items: center; padding: var(--space-6) var(--space-4); border: 2px dashed var(--field-border); text-align: center; }
    .drop bd-icon { color: var(--accent); }
    .drop.over { border-color: var(--accent); background: var(--accent-soft); }
    .tips, .file { display: grid; gap: var(--space-3); }
    .tips { justify-items: start; }
    .tips ul { display: grid; gap: var(--space-1); padding-left: 20px; list-style: disc; }
    .head { display: flex; align-items: center; justify-content: space-between; gap: var(--space-2); }
    .sheet, .tag { max-width: 360px; }
    .columns { list-style: none; padding: 0; }
    .columns li + li { border-top: 1px solid var(--border); }
    .columns label { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1.2fr) 190px; align-items: center; gap: var(--space-1) var(--space-3); padding: var(--space-2) 0; }
    .name { font-weight: 600; }
    select.off { color: var(--muted); }
    @media (max-width: 599px) {
      .columns label { grid-template-columns: minmax(0, 1fr); padding: var(--space-3) 0; }
      .sheet, .tag { max-width: none; }
    }
  `,
  host: { '(document:dragover)': '$event.preventDefault()', '(document:drop)': 'dropped($event)' },
})
export class ImportPage {
  protected readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly injector = inject(Injector);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');

  protected readonly fields = FIELDS;
  protected readonly headings = { choose: '1. Choose your list', match: '2. What is in each column?', check: '3. Look before you save', done: 'Done' };
  protected readonly step = signal<'choose' | 'match' | 'check' | 'done'>('choose');
  protected readonly files = signal<ListFile[]>([]);
  protected readonly over = signal(false);
  protected readonly limits = signal<Record<string, number> | null>(null);
  protected readonly busy: Signal<boolean> = computed(() => this.files().some((f) => f.busy()));
  protected readonly toAdd = computed(() => this.files().some((f) => f.report()?.totals.companies));
  /** When the first and the last file with new companies were saved: the list shows what was added between. */
  protected readonly added = computed(() => {
    const times = this.files().filter((f) => f.saved()).flatMap((f) => f.report()?.importedUtc ?? []);
    return times.length ? { importedFrom: times[0], importedTo: times.at(-1)! } : null;
  });

  constructor() {
    this.api.helpNumbers().then((n) => this.limits.set(n), () => undefined); // without them the server still says what is too large
  }

  protected isAll = (sheet: string): boolean => sheet.trim().toLowerCase() === 'all';

  protected chosen(pick: HTMLInputElement): void {
    const files = [...(pick.files ?? [])];
    pick.value = ''; // so that the same file can be chosen again
    void this.take(files);
  }

  protected dropped(event: DragEvent): void {
    event.preventDefault(); // anywhere on the page: the browser would open the file instead
    this.over.set(false);
    if (this.step() === 'choose' && this.account.isManager()) void this.take([...(event.dataTransfer?.files ?? [])]);
  }

  private async take(files: File[]): Promise<void> {
    if (!files.length) return;
    this.files.set(files.map((f) => new ListFile(f.name, f)));
    this.go('match');
    await Promise.all(this.files().map((f) => this.open(f)));
  }

  private async open(f: ListFile): Promise<void> {
    const most = this.limits()?.['importMegabytes'];
    if (most && f.content.size > most * 1024 * 1024) return f.problem.set(problemOf(`The file is larger than ${most} MB. Split it into smaller files.`));
    try {
      // Kept as it is now: saving it in Excel meanwhile must not change what was looked at.
      f.content = new File([await f.content.arrayBuffer()], f.name);
    } catch {
      return f.problem.set(problemOf('The file could not be opened. Close it in other programs and choose it again.'));
    }
    await this.inspect(f);
  }

  protected inspect = (f: ListFile): Promise<boolean> =>
    this.run(f, async () => {
      const info = await this.api.importColumns(f.content, f.sheet);
      f.fields = Object.fromEntries(info.columns.map((c) => [c.index, c.suggested]));
      f.sheet = info.sheet ?? '';
      f.info.set(info);
    });

  protected remove(f: ListFile): void {
    this.files.update((all) => all.filter((x) => x !== f));
    if (!this.files().length) this.go('choose');
  }

  protected async check(): Promise<void> {
    // A file that could not be read has its message on the screen, and has to be removed first.
    const good = await Promise.all(this.files().map((f) => (f.info() ? this.run(f, async () => f.report.set(await this.api.previewImport(f.content, f.choices()))) : false)));
    if (good.every(Boolean)) this.go('check');
    else afterNextRender(() => document.querySelector('.file .bd-error')?.scrollIntoView({ block: 'center' }), { injector: this.injector });
  }

  /** One file after the other, each all or nothing. One that fails does not stop the others. */
  protected async save(): Promise<void> {
    if (this.busy()) return;
    for (const f of this.files()) {
      if (f.saved()) continue;
      await this.run(f, async () => {
        f.report.set(await this.api.confirmImport(f.content, f.choices(), f.report()!.fileHash));
        f.saved.set(true);
      });
    }
    this.go('done');
  }

  protected download = (f: ListFile): Promise<boolean> =>
    this.run(f, async () => {
      const url = URL.createObjectURL(await this.api.importErrors(f.content, f.choices()));
      const link = Object.assign(document.createElement('a'), { href: url, download: `${f.name.replace(/\.[^.]+$/, '')}-to-fix.csv` });
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 10_000);
    });

  protected see = (when: { importedFrom: string; importedTo: string }): Promise<boolean> => this.router.navigate(['/companies'], { queryParams: when });

  protected restart(): void {
    this.files.set([]);
    this.go('choose');
  }

  protected go(step: 'choose' | 'match' | 'check' | 'done'): void {
    this.step.set(step);
    // The keyboard and the screen reader go on where the new step begins.
    afterNextRender(() => {
      this.heading().nativeElement.focus({ preventScroll: true });
      window.scrollTo({ top: 0 });
    }, { injector: this.injector });
  }

  private async run(f: ListFile, action: () => Promise<void>): Promise<boolean> {
    f.busy.set(true);
    f.problem.set(null);
    try {
      await action();
      return true;
    } catch (error) {
      f.problem.set(toProblem(error));
      return false;
    } finally {
      f.busy.set(false);
    }
  }
}

const problemOf = (message: string): Problem => ({ status: 0, code: 'file', message, fields: {} });
