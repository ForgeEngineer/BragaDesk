/** The little Markdown the help uses: headings, paragraphs, lists, **names of buttons** and [links](/where). Never HTML. */
export interface Inline {
  text: string;
  /** The name of something on screen. */
  strong?: boolean;
  /** "help:deals" is a page of the help, "/settings#email" a place in the app. */
  href?: string;
}

export type Block = { kind: 'heading' | 'paragraph'; text: Inline[] } | { kind: 'list' | 'steps'; items: Inline[][] };

const INLINE = /\*\*(.+?)\*\*|\[(.+?)\]\((.+?)\)/g;

export function parseInline(text: string): Inline[] {
  const parts: Inline[] = [];
  let at = 0;
  for (const found of text.matchAll(INLINE)) {
    if (found.index > at) parts.push({ text: text.slice(at, found.index) });
    parts.push(found[1] ? { text: found[1], strong: true } : { text: found[2], href: found[3] });
    at = found.index + found[0].length;
  }
  if (at < text.length) parts.push({ text: text.slice(at) });
  return parts;
}

export function parseBlocks(markdown: string): Block[] {
  return markdown
    .replace(/\r\n/g, '\n')
    .split(/\n{2,}/)
    .map((block) => block.trim())
    .filter(Boolean)
    .flatMap((block): Block[] => {
      const lines = block.split('\n');
      if (/^#+ /.test(lines[0])) {
        const heading: Block = { kind: 'heading', text: parseInline(lines[0].replace(/^#+ /, '')) };
        return lines.length > 1 ? [heading, ...parseBlocks(lines.slice(1).join('\n'))] : [heading];
      }
      const marker = /^- /.test(lines[0]) ? /^- / : /^\d+\. /.test(lines[0]) ? /^\d+\. / : null;
      if (!marker) return [{ kind: 'paragraph', text: parseInline(lines.join(' ')) }];
      const items: string[] = [];
      for (const line of lines) {
        if (marker.test(line)) items.push(line.replace(marker, ''));
        else items[items.length - 1] += ` ${line.trim()}`;
      }
      return [{ kind: marker.source === '^- ' ? 'list' : 'steps', items: items.map(parseInline) }];
    });
}

/** "# Title" and what follows it, up to the next one. */
export function splitTitle(markdown: string): { title: string; body: string } {
  const [first, ...rest] = markdown.replace(/\r\n/g, '\n').trimStart().split('\n');
  return { title: first.replace(/^# /, '').trim(), body: rest.join('\n').trim() };
}

/** A file with many "# key" sections. */
export const splitSections = (markdown: string): Map<string, string> =>
  new Map(
    markdown
      .replace(/\r\n/g, '\n')
      .split(/^# /m)
      .slice(1)
      .map((section) => {
        const { title, body } = splitTitle(`# ${section}`);
        return [title, body];
      }),
  );

const ONE: Record<string, string> = { people: 'person', tries: 'try' };

/** "{followUpDays days}" → "7 days", or "1 day". An unknown name stays as it is: a test finds it. */
export const fillNumbers = (text: string, numbers: Readonly<Record<string, number | string>>): string =>
  text.replace(/\{(\w+)(?: (\w+))?\}/g, (whole, name: string, unit?: string) => {
    const value = numbers[name];
    if (value === undefined) return whole;
    const shown = typeof value === 'number' ? value.toLocaleString('en-US') : value;
    return unit ? `${shown} ${value === 1 ? (ONE[unit] ?? unit.replace(/s$/, '')) : unit}` : shown;
  });

export const plain = (parts: Inline[]): string => parts.map((p) => p.text).join('');
