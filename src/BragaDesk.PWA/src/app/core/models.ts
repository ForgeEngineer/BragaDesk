// What the API sends. Enums are integers, dates without a time are 'YYYY-MM-DD', instants are UTC ISO strings.

export const ActivityType = { Call: 1, Email: 2, Meeting: 3, Note: 4, LinkedIn: 5 } as const;
export type ActivityType = (typeof ActivityType)[keyof typeof ActivityType];

export const Direction = { Outbound: 1, Inbound: 2, Internal: 3 } as const;
export type Direction = (typeof Direction)[keyof typeof Direction];

export const ACTIVITY_LABELS: Record<ActivityType, string> = {
  1: 'Call',
  2: 'Email',
  3: 'Meeting',
  4: 'Note',
  5: 'LinkedIn message',
};

export interface Option {
  value: number;
  label: string;
}

export const STATUSES: readonly Option[] = [
  { value: 1, label: 'Lead' },
  { value: 2, label: 'Customer' },
  { value: 3, label: 'Past customer' },
  { value: 4, label: 'Not interested' },
];

export const SOURCES: readonly Option[] = [
  { value: 1, label: 'Website' },
  { value: 2, label: 'Referral' },
  { value: 3, label: 'LinkedIn' },
  { value: 4, label: 'Ad' },
  { value: 5, label: 'Walk-in' },
  { value: 6, label: 'Import' },
  { value: 7, label: 'Other' },
];

export const DEAL_STAGES: readonly Option[] = [
  { value: 1, label: 'New' },
  { value: 2, label: 'Contacted' },
  { value: 3, label: 'Meeting' },
  { value: 4, label: 'Proposal sent' },
  { value: 5, label: 'Won' },
  { value: 6, label: 'Lost' },
];

export const Stage = { New: 1, Contacted: 2, Meeting: 3, ProposalSent: 4, Won: 5, Lost: 6 } as const;
export const OPEN_STAGES = DEAL_STAGES.filter((s) => s.value < Stage.Won);

export const LEAD = 1;
export const CUSTOMER = 2;
export const NOT_INTERESTED = 4;

export const labelOf = (options: readonly Option[], value: number): string =>
  options.find((o) => o.value === value)?.label ?? '';

export interface Paged<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  /** Only in the order "nearest", with a starting place: how many of all have no distance. */
  withoutDistance?: number;
}

export interface NextStep {
  taskId: string;
  title: string;
  dueOn: string | null;
}

export interface PrimaryContact {
  id: string;
  name: string;
  title: string | null;
  email: string | null;
  phone: string | null;
  linkedInUrl: string | null;
  doNotContact: boolean;
}

/** What a column of an imported file becomes: 1 Company … 14 Note, 15 Don't import, 16 ZIP code (pages/import.ts has the names). */
export type ImportField = number;

export interface ImportFileInfo {
  /** Empty for a .csv. */
  sheets: string[];
  sheet: string | null;
  rows: number;
  columns: { index: number; name: string; example: string | null; suggested: ImportField }[];
}

export interface ImportRow {
  row: number;
  company: string | null;
  /** 1 added, 2 skipped, 3 error */
  action: 1 | 2 | 3;
  people: number;
  reason: string | null;
  message: string | null;
}

export interface ImportReport {
  fileHash: string;
  sheet: string | null;
  totals: { companies: number; people: number; skipped: number; errors: number };
  rows: ImportRow[];
  /** When the new companies were saved. null for a preview, or when there were none. */
  importedUtc: string | null;
}

export interface Company {
  id: string;
  name: string;
  website: string | null;
  phone: string | null;
  email: string | null;
  industry: string | null;
  city: string | null;
  state: string | null;
  zipCode: string | null;
  /** From "Where you start from"; null when it isn't known. */
  distanceMiles: number | null;
  status: number;
  source: number;
  doNotContact: boolean;
  tags: string[];
  createdUtc: string;
  updatedUtc: string;
  primaryContact: PrimaryContact | null;
  nextStep: NextStep | null;
  /** There is no next step, and there should be: they were contacted before or have an open deal. */
  needsNextStep: boolean;
  /** "This address doesn't work." */
  emailFails: boolean;
  /** Who on the team is in charge, or nobody. */
  inChargeUserId?: string | null;
}
export interface CompanyDetails {
  company: Company;
  counts: { people: number; openDeals: number; openTasks: number };
}

export interface CompanyViewCounts {
  all: number;
  neverContacted: number;
  waitingOnReply: number;
  activeDeal: number;
  customers: number;
}

export interface Person {
  id: string;
  name: string;
  title: string | null;
  email: string | null;
  phone: string | null;
  linkedInUrl: string | null;
  companyId: string | null;
  companyName: string | null;
  /** To their company. */
  distanceMiles: number | null;
  /** "This address doesn't work." */
  emailFails: boolean;
  isPrimaryContact: boolean;
  status: number;
  effectiveStatus: number;
  source: number;
  doNotContact: boolean;
  effectiveDoNotContact: boolean;
  tags: string[];
  createdUtc: string;
  updatedUtc: string;
  nextStep: NextStep | null;
  /** As for companies: never contacted and no open deal means nothing is missing. */
  needsNextStep: boolean;
  /** The one in charge of the company, when there is one. */
  inChargeUserId?: string | null;
}

export interface TaskItem {
  id: string;
  title: string;
  dueOn: string | null;
  completedUtc: string | null;
  isCompleted: boolean;
  companyId: string | null;
  companyName: string | null;
  personId: string | null;
  personName: string | null;
  dealId: string | null;
  createdByUserId?: string | null;
  /** Whose task it is. */
  assignedToUserId?: string | null;
  completedByUserId?: string | null;
}
export interface Deal {
  id: string;
  title: string;
  companyId: string | null;
  companyName: string | null;
  personId: string | null;
  personName: string | null;
  stage: number;
  isOpen: boolean;
  value: number | null;
  expiresOn: string | null;
  expectedCloseOn: string | null;
  proposalUrl: string | null;
  wonUtc: string | null;
  lostUtc: string | null;
  lostReason: string | null;
  createdUtc: string;
  nextStep: NextStep | null;
  /** The one in charge of its company or person. */
  inChargeUserId?: string | null;
}
export interface DealFields {
  title: string;
  companyId: string | null;
  personId: string | null;
  value: number | null;
  expiresOn: string | null;
  expectedCloseOn: string | null;
  proposalUrl: string | null;
}

/** One stage of the board. The count and total cover the whole stage, not only the deals sent. */
export interface BoardColumn {
  stage: number;
  count: number;
  /** Adds only the values someone entered. */
  total: number;
  withoutValue: number;
  deals: Deal[];
  hasMore: boolean;
}

export interface Board {
  wonWithinDays: number;
  columns: BoardColumn[];
}

export interface Activity {
  id: string;
  type: ActivityType;
  direction: Direction;
  occurredUtc: string;
  summary: string;
  companyId: string | null;
  personId: string | null;
  dealId: string | null;
  companyName: string | null;
  personName: string | null;
  dealTitle: string | null;
  isImported: boolean;
  /** Sent from here: its text can be shown. */
  emailId: string | null;
  /** A message from this user's own mailbox. */
  replyId: string | null;
  subject: string | null;
  /** An automatic reply, or an email that came back. */
  isNoContact: boolean;
  /** Who did it. Empty for import notes, and when nobody knows any more. */
  byUserId?: string | null;
  /** "No reply needed": when somebody said so, and who. */
  noReplyNeededUtc?: string | null;
  noReplyNeededByUserId?: string | null;
}

// ---- Email

export const MailboxState = { NotConnected: 1, Connected: 2, PasswordNeeded: 3, NotSetUp: 4 } as const;
export const EmailStatus = { Sending: 1, Sent: 2, Failed: 3, Unknown: 4 } as const;

/** There is no password in it: it never comes back from the server. */
export interface MailboxSettings {
  fromName: string;
  emailAddress: string;
  username: string;
  smtpHost: string;
  smtpPort: number;
  imapHost: string | null;
  imapPort: number | null;
  saveCopy: boolean;
}

export interface Mailbox {
  state: number;
  message: string | null;
  settings: MailboxSettings | null;
  sentToday: number;
  dailyLimit: number;
  limits: { dailyLimit: { default: number; min: number; max: number }; smtpPorts: number[]; imapPorts: number[] };
  /** Connected, with an incoming server. */
  readsReplies: boolean;
  lastCheckedUtc: string | null;
  /** Why the last check failed, ready to show. */
  checkProblem: string | null;
  /** Messages kept from the mailbox. */
  savedMessages: number;
}

// ---- Messages found in the mailbox

export const MailKind = { Reply: 1, Automatic: 2, Undelivered: 3, SentElsewhere: 4 } as const;
export const MailQuestion = { WhoIsIt: 1, AddPerson: 2, StopWriting: 3 } as const;

export interface ReplyNews {
  id: string;
  kind: number;
  name: string;
  companyName: string | null;
  companyId: string | null;
  personId: string | null;
  subject: string;
  /** The beginning of what they wrote. */
  excerpt: string;
  occurredUtc: string;
  question: number | null;
  /** It set Do not contact, and that can be undone. */
  optedOut: boolean;
  addressFails: boolean;
  isSeen: boolean;
}
export interface ReplyContact {
  companyId: string | null;
  personId: string | null;
  name: string;
}
/** The whole message. Text from outside: only ever shown as text. */
export interface Reply {
  about: ReplyNews;
  fromName: string | null;
  fromAddress: string | null;
  text: string;
  earlierText: string | null;
  files: string[];
  isCut: boolean;
  isErased: boolean;
  contacts: ReplyContact[];
  canReply: boolean;
  /** Set while it waits for an answer on Today. */
  waits: WaitingMessage | null;
}
/** What "No reply needed" is about: a company or a person without one, and the last message the user was shown. */
export interface WaitingMessage {
  companyId?: string | null;
  personId?: string | null;
  messageId: string;
}

export interface MailServers {
  smtpHost: string;
  smtpPort: number;
  imapHost: string;
  imapPort: number;
  saveCopy: boolean;
  note: string | null;
}

export interface MailboxCheckPart {
  name: string;
  /** Null: there was nothing to check. */
  works: boolean | null;
  message: string;
}

export interface MailboxCheck {
  sending: MailboxCheckPart;
  incoming: MailboxCheckPart;
  sentFolder: MailboxCheckPart;
}

/** What is shown before sending. */
export interface ComposeEmail {
  fromName: string;
  fromAddress: string;
  toName: string | null;
  to: string | null;
  recentlyEmailed: string | null;
  sentToday: number;
  dailyLimit: number;
  problem: string | null;
}

export interface EmailInput {
  key: string;
  companyId?: string;
  personId?: string;
  /** The message of theirs that this answers. */
  answersId?: string;
  to: string;
  subject: string;
  body: string;
  includeFooter: boolean;
  followUp: boolean;
  followUpOn?: string;
  /** The footer as the screen showed it; when it is no longer that, nothing is sent. */
  seenFooter: string;
  evenIfRecent: boolean;
  observationAgain: boolean;
  wordsAnyway: boolean;
  /** What a teammate did, as it was shown when the user said "Contact them anyway". Something newer is asked about again. */
  seenContact?: string;
}
/** What the user answered about one message. */
export type MessageAnswers = Pick<EmailInput, 'evenIfRecent' | 'observationAgain' | 'wordsAnyway' | 'seenContact'>;
/** Before contacting somebody: "Ana called them yesterday.", or null when there is nothing to ask. */
export interface ContactCheck {
  text: string | null;
  seen: string | null;
}

/** How an email went. */
export interface SentEmail {
  id: string;
  key: string;
  status: number;
  problem: string | null;
  notice: string | null;
  toName: string;
  toAddress: string;
  subject: string;
  companyId: string | null;
  personId: string | null;
  startedUtc: string;
}

export interface EmailText {
  fromName: string;
  fromAddress: string;
  toName: string;
  toAddress: string;
  subject: string;
  text: string;
  body: string;
}

export interface TagCount {
  tag: string;
  count: number;
}

/** Somebody who uses this account. */
export interface TeamMember {
  id: string;
  name: string;
}
export interface Me {
  userId: string;
  email: string;
  name: string;
  accountId: string;
  accountName: string;
  role: string;
  /** The introduction was finished or skipped. */
  introductionSeen: boolean;
  /** "Getting started" on Today is finished or hidden. */
  gettingStartedHidden: boolean;
  /** Everybody in the account, this user too. */
  team?: TeamMember[];
  /** People who were removed: only their names, for what they did. */
  leftTeam?: TeamMember[];
  /** Only in the public demo. */
  demo?: Demo | null;
}

/** An account of the public demo. */
export interface Demo {
  /** Then everything in it is deleted. */
  endsUtc: string;
  hasSampleData: boolean;
  /** False for somebody who only looks around: they have no password. */
  canSignInAgain: boolean;
}

/** The API's two roles. On screen: "Manager" and "Member". */
export type Role = 'Owner' | 'Member';
export const ROLE_LABELS: Record<Role, string> = { Owner: 'Manager', Member: 'Member' };

/** Something that happened, without what was said or written. */
export interface TeamThing {
  id: string;
  type: ActivityType;
  direction: Direction;
  occurredUtc: string;
  byUserId: string;
  /** The company, else the person. Null when it was deleted. */
  with: string | null;
  companyId: string | null;
  personId: string | null;
}

export interface TeamMemberWork {
  id: string;
  name: string;
  role: Role;
  calls: number;
  emails: number;
  meetings: number;
  notes: number;
  linkedInMessages: number;
  last: TeamThing | null;
  customers: number;
  openTasks: number;
  overdueTasks: number;
}

export interface TeamWork {
  /** How many days the numbers are for. */
  days: number;
  people: TeamMemberWork[];
  latest: TeamThing[];
}

/** For a member only id, name and role are there. */
export interface TeamPerson {
  id: string;
  name: string;
  role: Role;
  email?: string | null;
  customers?: number | null;
  openTasks?: number | null;
  resetLinkExpiresUtc?: string | null;
}

export interface Invite {
  id: string;
  email: string;
  role: Role;
  invitedBy: string | null;
  expiresUtc: string;
  isExpired: boolean;
}

export interface TeamPage {
  people: TeamPerson[];
  /** Null for a member, like `left`. */
  invites: Invite[] | null;
  left: TeamPerson[] | null;
  maxPeople: number;
}

/** What an invited person sees before joining. */
export interface OpenInvite {
  accountName: string;
  invitedBy: string | null;
  email: string;
  role: Role;
  emailTaken: boolean;
}

export interface OpenReset {
  name: string;
  email: string;
}

/** The first steps, each true once it was really done. */
export interface GettingStarted {
  address: boolean;
  mailbox: boolean;
  template: boolean;
  company: boolean;
  contact: boolean;
}

export interface AccountSettingsFields {
  accountName: string;
  timeZoneId: string;
  followUpCadenceDays: number;
  followUpMaxAttempts: number;
  staleDealDays: number;
  dailyNewContacts: number;
  /** Empty: suggest anyone. */
  focusTags: string[];
  postalAddress: string | null;
  aiEnabled: boolean;
  aiDailyCapUsd: number;
  aiMonthlyCapUsd: number;
  aboutMyWork: string | null;
  neverUseWords: string[];
  whatWeDo: string | null;
  website: string | null;
  optOutSentence: string;
  /** A ZIP code, or a city and state. */
  startingPlace: string | null;
  newContactsNearestFirst: boolean;
}

/** What a save of the settings sends: what is left out stays as it is. */
export type SettingsChange = Pick<AccountSettingsFields, 'timeZoneId' | 'followUpCadenceDays' | 'followUpMaxAttempts' | 'staleDealDays'> &
  Partial<AccountSettingsFields>;

export interface SettingRange {
  default: number;
  min: number;
  max: number;
}

export interface AccountSettings extends AccountSettingsFields {
  limits: {
    followUpCadenceDays: SettingRange;
    followUpMaxAttempts: SettingRange;
    staleDealDays: SettingRange;
    accountNameMaxLength: number;
    dailyNewContacts: SettingRange;
    postalAddressMaxLength: number;
    aiDailyCapUsd: SettingRange;
    aiMonthlyCapUsd: SettingRange;
    aboutMyWorkMaxLength: number;
    neverUseWordsMaxCount: number;
    neverUseWordMaxLength: number;
    captureTextMaxLength: number;
    draftInstructionMaxLength: number;
    whatWeDoMaxLength: number;
    websiteMaxLength: number;
    optOutSentenceMaxLength: number;
    defaultOptOutSentence: string;
    startingPlaceMaxLength: number;
    zipCodeMaxLength: number;
    templates: { nameMaxLength: number; subjectMaxLength: number; bodyMaxLength: number; placeholders: string[] };
  };
}

export interface Registration {
  isOpen: boolean;
  passwordMinLength: number;
}

export interface CompanyFields {
  name: string;
  website: string;
  phone: string;
  email: string;
  industry: string;
  city: string;
  state: string;
  zipCode: string;
  source: number;
}

export interface PersonFields {
  name: string;
  title: string;
  email: string;
  phone: string;
  linkedInUrl: string;
  source: number;
}

export interface ActivityInput {
  type: ActivityType;
  direction: Direction;
  summary: string;
  /** Left out: the server's now. */
  occurredUtc?: string;
  companyId?: string;
  personId?: string;
  dealId?: string;
  /** The observation that was in the message being logged: it is marked as used. */
  usedObservation?: string;
}

// ---- Today

/** Why something is on Today, in order of importance. Decides the main action; never shown. */
export const Reason = {
  Replied: 1, QuoteExpired: 2, TaskOverdue: 3, TaskDueToday: 4, DealWon: 5, FollowUpDue: 6, DealNeedsAttention: 7, NoReplyAfterAllAttempts: 8,
  AddressFails: 10,
} as const;

export interface TodayReason {
  reason: number;
  text: string;
  dealId: string | null;
  taskId: string | null;
  taskDueOn: string | null;
  repliedBy: ActivityType | null;
  /** The email they replied with, when it was read from the mailbox, and how it begins. */
  replyId: string | null;
  excerpt: string | null;
  /** For a reply: the last message it is about. */
  lastMessageId?: string | null;
  /** In a team: whose task it is, or whom they replied to. */
  userId?: string | null;
}
/** A company, a person without one, or a task on its own (neither). */
export interface TodayItem {
  id: string;
  name: string;
  /** Never empty, most important first. */
  reasons: TodayReason[];
  canContact: boolean;
  company: Company | null;
  person: Person | null;
}

export interface NewContacts {
  daily: number;
  madeToday: number;
  doneForToday: boolean;
  companies: Company[];
  remaining: number;
  focusTags: string[];
}

export interface Today {
  today: string;
  greeting: string;
  headline: string | null;
  total: number;
  items: TodayItem[];
  newContacts: NewContacts | null;
  week: string;
  /** In a team: the whole team's list, not only the user's own. */
  showsEverybody?: boolean;
}

export interface SnoozeSubject {
  companyId?: string;
  personId?: string;
}

// ---- Messages

export const Channel = { Email: 1, LinkedIn: 2 } as const;
export type Channel = (typeof Channel)[keyof typeof Channel];
export const CHANNELS: readonly Option[] = [
  { value: Channel.Email, label: 'Email' },
  { value: Channel.LinkedIn, label: 'LinkedIn' },
];

export interface TemplateFields {
  name: string;
  channel: Channel;
  subject: string | null;
  body: string;
  /** "Use exactly as written": no AI draft from it. */
  useAsWritten: boolean;
}

export interface MessageTemplate extends TemplateFields {
  id: string;
  /** It has an address or opt-out sentence of its own, from before the app added them. */
  hasOwnFooter: boolean;
}

/** A template filled in for someone. A placeholder still in it has nothing to put there. */
export interface FilledMessage {
  channel: Channel;
  subject: string | null;
  body: string;
}

/** Something a message can't go out without. */
export const Piece = { Observation: 1, WhatWeDo: 2, MyName: 3, MyBusiness: 4, Company: 5, FirstName: 6, PostalAddress: 7 } as const;

/** What the user noticed about a company, or a person without one. */
export interface Observation {
  text: string | null;
  writtenUtc: string | null;
  isOld: boolean;
  /** "You used this on Dec 28 with Odette." */
  usedNote: string | null;
  /** "You wrote this on Oct 3." */
  oldNote: string | null;
  maxLength: number;
}

/** All that "Write message" needs to know about a contact, with or without a mailbox. */
export interface MessageContext {
  /** Exactly what goes under an email; null while there is no postal address. */
  footer: string | null;
  /** False once they have replied: then it is a choice. */
  footerRequired: boolean;
  /** Pieces there is nothing for. */
  empty: number[];
  observation: Observation;
  /** Whose observation it is. */
  companyId: string | null;
  personId: string | null;
}

/** A message that leaves without "Send". The answer is the complete text. */
export interface MessageCheckInput {
  answersId?: string;
  companyId?: string;
  personId?: string;
  channel: Channel;
  subject: string | null;
  body: string;
  includeFooter: boolean;
  seenFooter: string;
}

/** `isDraft` false: the AI's drafts did not pass our checks, so this is the plain template. */
export interface DraftedMessage {
  message: FilledMessage;
  isDraft: boolean;
}

// ---- AI

export const AiState = { On: 1, Off: 2, NotSetUp: 3, DailyCap: 4, MonthlyCap: 5 } as const;

export interface AiStatus {
  state: number;
  /** Why it is not on, ready to show. */
  message: string | null;
  isNearCap: boolean;
  usedTodayUsd: number;
  usedThisMonthUsd: number;
  dailyCapUsd: number;
  monthlyCapUsd: number;
  /** Only in the public demo: the sentences it has a prepared answer for. */
  examples?: string[];
}

// ---- "What happened?"

/** A person (with their company, if any), or a company. */
export interface Contact {
  personId: string | null;
  companyId: string | null;
  personName: string | null;
  companyName: string | null;
  doNotContact: boolean;
}

export const ContactState = { Found: 1, Choose: 2, New: 3, Missing: 4 } as const;

/** `words`: what the text says. Set while `on` is null: the day could not be worked out, so ask. */
export interface WrittenDay {
  on: string | null;
  words: string | null;
}

export interface CaptureProposal {
  /** Not empty: about more than one customer, and nothing is proposed. */
  otherCustomers: string[];
  contact: {
    state: number;
    options: Contact[];
    newPersonName: string | null;
    newCompanyName: string | null;
    newInCompany: Contact | null;
    mentions: string | null;
  } | null;
  reading: {
    type: ActivityType;
    direction: Direction;
    when: WrittenDay;
    tasks: { title: string; due: WrittenDay }[];
    deal: { isUpdate: boolean; title: string; value: number | null; valueWords: string | null; stage: number | null; expires: WrittenDay } | null;
    phone: string | null;
    email: string | null;
    asksNoContact: boolean;
    /** The only amount in the text, when nobody said it is the deal's value: ask. */
    askValue: number | null;
  } | null;
  /** Teammates the text names. Never acted on: the user says who does what. */
  teammates?: string[];
}

export interface OpenDeal {
  id: string;
  title: string;
  stage: number;
  value: number | null;
  expiresOn: string | null;
}

/** What the user approved. */
export interface CaptureInput {
  contact: { personId?: string; companyId?: string; newPersonName?: string; newCompanyName?: string };
  activity?: { type: ActivityType; direction: Direction; summary: string; occurredOn?: string };
  tasks: { title: string; dueOn: string | null; assignedToUserId?: string }[];
  /** Left out: who is in charge stays as it is. */
  inCharge?: { userId: string | null };
  deal?: { id?: string; title?: string; value?: number; changeValue?: boolean; stage?: number; expiresOn?: string };
  phone?: string;
  email?: string;
  optOut?: { wholeCompany: boolean };
}
