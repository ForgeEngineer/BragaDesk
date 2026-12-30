/** Every page and window, and the section of screens.md that explains it. A new page or window needs one: see help.spec.ts. */
export const SCREENS = [
  'sign-in', 'register', 'demo', 'demo-register', 'demo-over', 'about-demo', 'today', 'companies', 'import', 'company', 'people', 'person', 'deals', 'deal', 'activity', 'settings', 'team', 'team-tasks', 'join', 'reset', 'help', 'about', 'not-found',
  'what-happened', 'check-capture', 'log', 'add-task', 'change-task', 'write-message', 'message', 'email-choice', 'company-form',
  'person-form', 'first-person', 'deal-form', 'lose-deal', 'next-step', 'template-form', 'invite', 'team-link', 'remove-from-team', 'confirm',
] as const;
export type ScreenKey = (typeof SCREENS)[number];

/** The small "?" next to a word, and the word. What it means is in words.md. */
export const WORDS = {
  noticed: 'What did you notice',
  reachable: 'Can be reached',
  'not-a-fit': 'Not a fit',
  skip: 'Skip for now',
  snooze: 'Snooze',
  'no-reply-needed': 'No reply needed',
  'do-not-contact': 'Do not contact',
  waiting: 'Waiting on reply',
  'active-deal': 'Active deal',
  'next-step': 'Next step',
  stages: 'Deal stages',
  expiry: 'Expiry date',
  tags: 'Tags',
  status: 'Status',
  'main-contact': 'Main contact',
  'as-written': 'Use exactly as written',
  'never-words': 'Words to never use',
  'follow-up-days': 'Days until a follow-up',
  tries: 'Follow-ups without a reply',
  'quiet-deal': 'Days until a deal is quiet',
  'new-people': 'New people a day',
  'daily-limit': 'Most emails in a day',
  'focus-tags': 'Focus tags',
  'starting-place': 'Where you start from',
  'new-people-order': 'Order of the new people on Today',
  'ai-caps': 'Spending limits',
  footer: 'What is added under your message',
  'in-charge': 'In charge',
  mine: 'Mine and Everybody',
  role: 'Manager and Member',
  'team-work': 'What the team is doing',
} as const;
export type WordKey = keyof typeof WORDS;

/** The pages of the help, in the order they are listed. Each is topics/{key}.md and /help/{key}. */
export const TOPICS = [
  'first-day', 'daily-routine', 'companies-and-people', 'first-email', 'replies', 'notes-and-tasks', 'deals', 'do-not-contact', 'importing',
  'team', 'turning-on-the-ai', 'settings', 'backups', 'words', 'not-working',
] as const;
export type TopicKey = (typeof TOPICS)[number];

export const isTopic = (key: string | null | undefined): key is TopicKey => (TOPICS as readonly string[]).includes(key ?? '');
