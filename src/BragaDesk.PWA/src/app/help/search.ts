import { Topic } from './content';
import { parseBlocks, plain } from './markdown';

export interface Found {
  topic: Topic;
  /** The piece of text the words are in. */
  excerpt: string;
}

const fold = (text: string): string => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

/** "reminder" also finds "remind", and "replies" finds "reply". */
const stem = (word: string): string => (word.length > 5 ? word.replace(/(ies|ers|er|ing|ed|s)$/, '') : word);

/** Topics with every word typed, those with the words in the title first. Nothing typed: all of them. */
export function searchTopics(topics: readonly Topic[], typed: string): Found[] {
  const wanted = fold(typed).split(/[^\p{L}\p{N}]+/u).filter(Boolean).map(stem);
  const all = topics.map((topic) => {
    const lines = parseBlocks(topic.body).flatMap((b) => ('items' in b ? b.items.map(plain) : [plain(b.text)]));
    const first = parseBlocks(topic.body).find((b) => b.kind === 'paragraph');
    const has = (text: string) => wanted.filter((word) => fold(text).includes(word)).length;
    const best = lines.reduce((a, b) => (has(b) > has(a) ? b : a), lines[0] ?? '');
    return {
      topic,
      excerpt: wanted.length ? best : first && 'text' in first ? plain(first.text) : '',
      fits: has([topic.title, ...lines].join('\n')) === wanted.length,
      rank: has(topic.title) * 10 + has(best),
    };
  });
  return all.filter((t) => t.fits).sort((a, b) => (wanted.length ? b.rank - a.rank : 0)).map(({ topic, excerpt }) => ({ topic, excerpt }));
}
