import { APP_NAME } from '../app-info';
import { ScreenKey, TOPICS, TopicKey, WordKey } from './keys';
import { fillNumbers, splitSections, splitTitle } from './markdown';
import screens from './screens.md';
import words from './words.md';
import backups from './topics/backups.md';
import companiesAndPeople from './topics/companies-and-people.md';
import dailyRoutine from './topics/daily-routine.md';
import deals from './topics/deals.md';
import doNotContact from './topics/do-not-contact.md';
import firstDay from './topics/first-day.md';
import firstEmail from './topics/first-email.md';
import importing from './topics/importing.md';
import notWorking from './topics/not-working.md';
import notesAndTasks from './topics/notes-and-tasks.md';
import replies from './topics/replies.md';
import settings from './topics/settings.md';
import team from './topics/team.md';
import turningOnTheAi from './topics/turning-on-the-ai.md';
import wordsExplained from './topics/words.md';

const FILES: Record<TopicKey, string> = {
  'first-day': firstDay,
  'daily-routine': dailyRoutine,
  'companies-and-people': companiesAndPeople,
  'first-email': firstEmail,
  replies,
  'notes-and-tasks': notesAndTasks,
  deals,
  'do-not-contact': doNotContact,
  importing,
  team,
  'turning-on-the-ai': turningOnTheAi,
  settings,
  backups,
  words: wordsExplained,
  'not-working': notWorking,
};

export interface Topic {
  key: TopicKey;
  title: string;
  body: string;
}

export type HelpNumbers = Readonly<Record<string, number>>;

/** All the help, loaded only when somebody asks for it. */
export class HelpContent {
  private readonly screenTexts = splitSections(screens);
  private readonly wordTexts = splitSections(words);

  readonly topics: Topic[] = TOPICS.map((key) => ({ key, ...splitTitle(FILES[key]) }));

  screen = (key: ScreenKey): string | undefined => this.screenTexts.get(key);
  word = (key: WordKey): string | undefined => this.wordTexts.get(key);
  topic = (key: TopicKey): Topic => this.topics.find((t) => t.key === key)!;
  /** For the tests: sections that belong to nothing. */
  sections = () => ({ screens: [...this.screenTexts.keys()], words: [...this.wordTexts.keys()] });
}

/** A line that starts with {team} is only for an account with more than one user: `team` is 1 then, else 0. */
const forTeam = (text: string, isTeam: boolean): string => (isTeam ? text.replace(/\{team\} /g, '') : text.replace(/^(- )?\{team\} .*(\n|$)/gm, ''));

export const fill = (text: string, numbers: HelpNumbers): string => fillNumbers(forTeam(text, !!numbers['team']), { ...numbers, app: APP_NAME });
