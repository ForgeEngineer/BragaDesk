import { routes } from '../app.routes';
import { HelpContent, fill } from './content';
import { SCREENS, TOPICS, WORDS, WordKey, isTopic } from './keys';
import { fillNumbers, parseBlocks, parseInline, plain } from './markdown';
import { searchTopics } from './search';

const content = new HelpContent();
const texts = [
  ...SCREENS.map((key) => ({ where: `screens.md # ${key}`, text: content.screen(key) ?? '' })),
  ...(Object.keys(WORDS) as WordKey[]).map((key) => ({ where: `words.md # ${key}`, text: content.word(key) ?? '' })),
  ...content.topics.map((t) => ({ where: `topics/${t.key}.md`, text: `${t.title}\n${t.body}` })),
];

/** What the API sends (HelpNumbersDto), with any numbers. */
const NUMBERS = {
  followUpDays: 7, maxTries: 3, quietDealDays: 14, newPeopleADay: 5, emailsADay: 20, emailsADayMost: 50, aiDayUsd: 1, aiMonthUsd: 10, skipDays: 30, wonDays: 30,
  observationDays: 60, recentEmailDays: 3, firstLookDays: 30, checkMinutes: 5, importRows: 2000, importMegabytes: 5, tagsMost: 20, teamDays: 14, teamMost: 25, inviteDays: 7, resetHours: 24, teamWorkDays: 7, teamLatest: 10, team: 1,
};
const PLACEHOLDERS = /\{(FirstName|Company|Observation|MyName|MyBusiness|WhatWeDo|Website)\}/g;

/** The app's own files, tests left out. */
async function sources(): Promise<{ path: string; text: string }[]> {
  const { readFileSync, readdirSync } = await import(['node', 'fs'].join(':')); // put together, so that the bundler leaves it alone
  return (readdirSync('src/app', { recursive: true }) as string[])
    .map((path) => `/app/${path.replaceAll('\\', '/')}`)
    .filter((path) => path.endsWith('.ts') && !path.endsWith('.spec.ts') && !path.endsWith('.d.ts'))
    .map((path) => ({ path, text: readFileSync(`src${path}`, 'utf8') as string }));
}

describe('the help', () => {
  it('explains every page and window: what it is for, what one can do, and one example', () => {
    for (const key of SCREENS) {
      const headings = parseBlocks(content.screen(key) ?? '').flatMap((b) => (b.kind === 'heading' ? [plain(b.text)] : []));
      expect(headings, key).toEqual(['What this is for', 'What you can do here', 'Example']);
      expect(content.screen(key)!.split('\n')[0], key).not.toMatch(/^#|^$/);
    }
    for (const key of Object.keys(WORDS)) expect(content.word(key as WordKey), key).toBeTruthy();
    // And nothing is left over from a page or a word that is gone.
    expect(content.sections().screens.sort()).toEqual([...SCREENS].sort());
    expect(content.sections().words.sort()).toEqual(Object.keys(WORDS).sort());
    expect(content.topics.map((t) => t.key)).toEqual([...TOPICS]);
  });

  it('links only to topics and pages that exist', () => {
    const pages = routes.flatMap((r) => r.children ?? []).map((r) => `/${r.path}`);
    for (const { where, text } of texts) {
      for (const [, href] of text.matchAll(/\]\((.+?)\)/g)) {
        const good = href.startsWith('help:') ? isTopic(href.slice(5)) : pages.includes(href.split('#')[0]);
        expect(good, `${where}: ${href}`).toBe(true);
      }
    }
  });

  it('takes every number from the settings', () => {
    for (const { where, text } of texts) {
      const filled = fill(text, NUMBERS).replace(PLACEHOLDERS, '');
      expect(filled.match(/\{.*?\}/g), `${where} has a name nobody fills in`).toBeNull();
      // What is left after the names, the steps of a list and amounts of money in an example must have no digit at all.
      const typed = text.replace(/\{.*?\}/g, '').replace(/^\d+\. /gm, '').replace(/\$\d[\d,]*|\.ps1/g, '');
      expect(typed.match(/.*\d.*/g), `${where} has a number typed by hand`).toBeNull();
      expect(text.match(/\b(two|three|four|five|six|seven|ten|twenty|thirty|sixty) (days|weeks|times|tries|emails|minutes)\b/gi)?.filter((m) => m !== 'Ten minutes') ?? [], where).toEqual([]);
    }
  });

  it('uses short sentences', () => {
    for (const { where, text } of texts) {
      for (const block of parseBlocks(text)) {
        for (const line of 'items' in block ? block.items : [block.text]) {
          for (const sentence of plain(line).split(/(?<=[.?!:])\s+/)) {
            expect(sentence.split(/\s+/).length, `${where}: ${sentence}`).toBeLessThanOrEqual(26);
          }
        }
      }
    }
  });

  it('speaks of teammates only to a team', () => {
    const text = 'One.\n\n- a\n- {team} b\n- c\n\n{team} Two.\n\nThree.';
    expect(fill(text, { team: 1 })).toBe('One.\n\n- a\n- b\n- c\n\nTwo.\n\nThree.');
    expect(parseBlocks(fill(text, { team: 0 }))).toEqual(parseBlocks('One.\n\n- a\n- c\n\nThree.'));
    for (const { where, text } of texts.filter((t) => t.where !== 'topics/team.md' && !/words\.md # (in-charge|mine)/.test(t.where))) {
      expect(fill(text, { ...NUMBERS, team: 0 }), where).not.toMatch(/teammate|in charge|\*\*Mine/i);
    }
  });

  it('says "1 day" and "1 try"', () => {
    expect(fillNumbers('{a days}, {a tries}, {b days}, {b}', { a: 1, b: 2000 })).toBe('1 day, 1 try, 2,000 days, 2,000');
  });

  it('names only buttons and places that are on the screen with that very name', async () => {
    const files = await sources();
    const code = files.map((f) => f.text).join('\n').replace(/\s+/g, ' ').replace(/&ngsp;/g, ' ').replace(/\{\{[^}]*\? 'person' : 'company' \}\}/g, 'company').replace(/ ?([<>]) ?/g, '$1');
    const missing = texts.flatMap(({ where, text }) => [...text.matchAll(/\*\*(.+?)\*\*/g)].map((m) => ({ where, name: m[1] }))).filter(({ name }) => {
      const quoted = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
      return name !== '?' && !new RegExp(`[>'"\`]${quoted}(?= ?[<'"\`{@])`).test(code);
    });
    expect(missing).toEqual([]);
  });

  it('is there on every page and in every window', async () => {
    const files = (await sources()).filter((f) => !f.path.includes('/help/'));
    for (const { path, text } of files) {
      // A title without "?": only the one shown while the server can't be reached, and the component that makes the others.
      if (!/\/(app|shared\/help)\.ts$/.test(path)) expect(text, `${path} has an <h1> without help: use <bd-title help="...">`).not.toContain('<h1');
      for (const [tag] of text.matchAll(/<bd-(modal|title)\b[^]*?>/g)) expect(tag, path).toMatch(/\[?help\]?="/);
      // Windows are <bd-modal>. The others: the modal itself, the help panel, and the introduction, which is help.
      if (!/shared\/(modal|help|introduction)\.ts$/.test(path)) expect(text, `${path} has its own <dialog>`).not.toContain('<dialog');
    }
    const used = files.map((f) => f.text).join('\n');
    for (const key of SCREENS) expect(used, `"${key}" in screens.md belongs to nothing`).toMatch(new RegExp(`help(\\]?="|\\]="[^"]*')${key}['"]`));
    for (const key of Object.keys(WORDS)) expect(used, `"${key}" in words.md is asked for nowhere`).toMatch(new RegExp(`(about="|hint: ')${key}['"]`));
    for (const [, key] of used.matchAll(/kind: 'topic', key: '(.+?)'/g)) expect(isTopic(key), key).toBe(true);
  });

  it('never says who made it or who it was made for', () => {
    for (const { where, text } of texts) expect(text, where).not.toMatch(/braga|luis|prospect/i);
  });

  it('is found by the words people type', () => {
    const first = (typed: string) => searchTopics(content.topics, typed)[0]?.topic.key;
    expect(searchTopics(content.topics, '  ').length).toBe(TOPICS.length);
    expect(first('excel')).toBe('importing');
    expect(first('BACKUP')).toBe('backups');
    expect(first('AI turn on')).toBe('turning-on-the-ai');
    expect(searchTopics(content.topics, 'snooze').map((f) => f.topic.key)).toContain('daily-routine');
    expect(searchTopics(content.topics, 'snooze')[0].excerpt.toLowerCase()).toContain('snooze');
    expect(searchTopics(content.topics, 'reminder').map((f) => f.topic.key)).toContain('replies');
    expect(searchTopics(content.topics, 'zebra')).toEqual([]);
  });

  it('reads its little Markdown', () => {
    expect(parseInline('Press **Save** or [read](help:deals).')).toEqual([
      { text: 'Press ' }, { text: 'Save', strong: true }, { text: ' or ' }, { text: 'read', href: 'help:deals' }, { text: '.' },
    ]);
    expect(parseBlocks('## A\n\nb\nc\n\n- d\n  e\n- f\n\n1. g').map((b) => ('items' in b ? [b.kind, b.items.map(plain)] : [b.kind, plain(b.text)]))).toEqual([
      ['heading', 'A'], ['paragraph', 'b c'], ['list', ['d e', 'f']], ['steps', ['g']],
    ]);
  });
});
