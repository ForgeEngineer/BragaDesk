import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  AccountSettings, Activity, ActivityInput, AiStatus, Board, CaptureInput, CaptureProposal, Company, CompanyDetails, CompanyFields, CompanyViewCounts, ComposeEmail,
  GettingStarted, ImportFileInfo, ImportReport, Invite, Role, TeamPage, TeamWork,
  Deal, DealFields, DraftedMessage, EmailInput, EmailText, FilledMessage, MailServers, Mailbox, MailboxCheck, MailboxSettings, Me, Reply, ReplyNews, MessageAnswers, MessageCheckInput,
  MessageContext, MessageTemplate, Observation, OpenDeal, Paged,
  ContactCheck, Person, PersonFields, SentEmail, SettingsChange, SnoozeSubject, TagCount, TaskItem, TemplateFields, Today, WaitingMessage,
} from './models';

export type Query = Record<string, string | number | boolean | readonly string[]>;

/** Every call to the API. A successful write bumps `changes`, and whatever is on screen reloads itself (see live.ts). */
@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  readonly changes = signal(0);

  // ---- Account
  me = () => this.get<Me>('/auth/me');
  settings = () => this.get<AccountSettings>('/account/settings');
  saveSettings = (body: SettingsChange) => this.write<AccountSettings>('PUT', '/account/settings', body);
  helpNumbers = () => this.get<Record<string, number>>('/account/settings/help-numbers');
  gettingStarted = () => this.get<GettingStarted>('/today/getting-started');
  /** 1: the introduction was seen. 2: "Getting started" is finished or hidden. */
  /** keepalive: remembered also when the page is reloaded at once. */
  finishWelcome = (part: 1 | 2) => firstValueFrom(this.http.post<Me>('/api/v1/auth/me/welcome', { part }, { keepalive: true }));
  saveMyName = (name: string) => this.write<Me>('PUT', '/auth/me', { name });

  // ---- The team. A link is only in the answer that makes it.
  teamPage = () => this.get<TeamPage>('/team');
  teamWork = () => this.get<TeamWork>('/team/work');
  invite = (email: string, role: Role) => this.write<{ invite: Invite; token: string }>('POST', '/team/invites', { email, role });
  renewInvite = (id: string) => this.write<{ invite: Invite; token: string }>('POST', `/team/invites/${id}/new-link`);
  cancelInvite = (id: string) => this.write<void>('DELETE', `/team/invites/${id}`);
  setRole = (id: string, role: Role) => this.write<void>('PUT', `/team/members/${id}/role`, { role });
  removeFromTeam = (id: string, giveToUserId: string | null) => this.write<void>('POST', `/team/members/${id}/remove`, { giveToUserId });
  bringBack = (id: string) => this.write<void>('POST', `/team/members/${id}/bring-back`);
  resetLink = (id: string) => this.write<{ name: string; email: string; expiresUtc: string; token: string }>('POST', `/team/members/${id}/reset-link`);
  cancelResetLink = (id: string) => this.write<void>('DELETE', `/team/members/${id}/reset-link`);

  // ---- Today
  today = (query: Query) => this.get<Today>('/today', query);
  todayCount = () => this.get<{ count: number }>('/today/count');
  /** "Mine" or "Everybody", remembered for this user. */
  chooseTodayView = (everybody: boolean) => this.write<void>('PUT', '/today/view', { everybody });
  snooze = (body: SnoozeSubject & { reason: number; untilOn: string; taskIds: string[] }) => this.write<{ untilOn: string }>('POST', '/today/snooze', body);
  endSnooze = (body: SnoozeSubject & { tasks?: { id: string; dueOn: string | null }[] }) => this.write<void>('POST', '/today/end-snooze', body);
  /** `doneUtc` is for "Undo"; null: there was nothing left to mark. */
  noReplyNeeded = (body: WaitingMessage) => this.write<{ doneUtc: string | null }>('POST', '/today/no-reply-needed', body);
  undoNoReplyNeeded = (body: Omit<WaitingMessage, 'messageId'> & { doneUtc: string }) => this.write<void>('POST', '/today/undo-no-reply-needed', body);
  skipNewContact = (companyId: string) => this.write<{ untilOn: string }>('POST', '/today/skip', { companyId });

  // ---- AI and "What happened?"
  aiStatus = () => this.get<AiStatus>('/ai/status');
  /** Saves nothing. */
  proposeCapture = (body: { text: string; companyId?: string; personId?: string }) => this.send<CaptureProposal>('POST', '/capture/propose', body);
  confirmCapture = (body: CaptureInput) => this.write<{ companyId: string | null; personId: string | null; dealId: string | null; taskIds: string[] }>('POST', '/capture/confirm', body);
  captureDeals = (query: Query) => this.get<OpenDeal[]>('/capture/deals', query);

  // ---- Message templates
  templates = () => this.get<Paged<MessageTemplate>>('/templates', { pageSize: 100 });
  createTemplate = (body: TemplateFields) => this.write<MessageTemplate>('POST', '/templates', body);
  updateTemplate = (id: string, body: TemplateFields) => this.write<MessageTemplate>('PUT', `/templates/${id}`, body);
  deleteTemplate = (id: string) => this.write<void>('DELETE', `/templates/${id}`);
  addStarterTemplates = () => this.write<MessageTemplate[]>('POST', '/templates/starters');
  fillTemplate = (id: string, who: Query) => this.get<FilledMessage>(`/templates/${id}/message`, who);
  /** Saves nothing. */
  draftMessage = (id: string, body: { companyId?: string; personId?: string; instruction: string }) => this.send<DraftedMessage>('POST', `/templates/${id}/draft`, body);

  // ---- Messages, however they leave
  /** Did a teammate just contact them, or is one in charge? Changes nothing. */
  checkContact = (who: Query) => this.get<ContactCheck>('/messages/contact-check', who);
  messageContext = (who: Query) => this.get<MessageContext>('/messages/context', who);
  /** Saves nothing. */
  checkMessage = (body: MessageCheckInput & Partial<MessageAnswers>) => this.send<{ subject: string | null; text: string }>('POST', '/messages/check', body);
  observation = (kind: RecordKind, id: string) => this.get<Observation>(`/${kind}/${id}/observation`);
  writeObservation = (kind: RecordKind, id: string, text: string) => this.write<Observation>('PUT', `/${kind}/${id}/observation`, { text });
  observationStillTrue = (kind: RecordKind, id: string) => this.write<Observation>('POST', `/${kind}/${id}/observation/still-true`);

  // ---- The user's mailbox
  mailbox = () => this.get<Mailbox>('/mailbox');
  suggestServers = (email: string) => this.get<MailServers>('/mailbox/suggestion', { email });
  saveMailbox = (body: MailboxSettings & { password: string | null; dailyLimit: number }) => this.send<Mailbox>('PUT', '/mailbox', body);
  disconnectMailbox = (deleteMessages: boolean) => this.write<Mailbox>('DELETE', `/mailbox?deleteMessages=${deleteMessages}`);
  checkMailbox = () => this.write<Mailbox>('POST', '/mailbox/check');
  testMailbox = () => this.send<MailboxCheck>('POST', '/mailbox/test');
  sendTestEmail = (key: string) => this.send<SentEmail>('POST', '/mailbox/test-email', { key });

  // ---- Messages found in the mailbox
  replyNews = () => this.get<{ unseen: number; items: ReplyNews[] }>('/replies/news');
  reply = (id: string) => this.get<Reply>(`/replies/${id}`);
  seeReply = (id: string) => this.write<Reply>('POST', `/replies/${id}/seen`);
  setReplyContact = (id: string, contact: { companyId: string | null; personId: string | null }) => this.write<Reply>('PUT', `/replies/${id}/contact`, contact);
  addReplyPerson = (id: string, name: string | null) => this.write<Reply>('POST', `/replies/${id}/person`, { name });
  answerStopWriting = (id: string, stop: boolean) => this.write<Reply>('POST', `/replies/${id}/stop-writing`, { stop });
  undoReplyOptOut = (id: string) => this.write<Reply>('POST', `/replies/${id}/undo-opt-out`);

  // ---- Emails, one at a time
  composeEmail = (who: Query) => this.get<ComposeEmail>('/emails/compose', who);
  /** The same key never sends twice. How it went is in the answer's `status`. */
  sendEmail = (body: EmailInput) => this.write<SentEmail>('POST', '/emails', body);
  emailByKey = (key: string) => this.get<SentEmail>(`/emails/by-key/${key}`);
  unknownEmails = () => this.get<SentEmail[]>('/emails/unknown');
  emailText = (id: string) => this.get<EmailText>(`/emails/${id}`);
  emailWasSent = (id: string) => this.write<SentEmail>('POST', `/emails/${id}/was-sent`);
  sendEmailAgain = (id: string, key: string, seenContact?: string) => this.write<SentEmail>('POST', `/emails/${id}/send-again`, { key, seenContact });

  // ---- Companies
  companies = (query: Query) => this.get<Paged<Company>>('/companies', query);
  companyViewCounts = (query: Query) => this.get<CompanyViewCounts>('/companies/view-counts', query);
  companyTags = (query: Query = {}) => this.get<TagCount[]>('/companies/tags', query);
  company = (id: string) => this.get<CompanyDetails>(`/companies/${id}`);
  companyTimeline = (id: string, query: Query) => this.get<Paged<Activity>>(`/companies/${id}/timeline`, query);
  createCompany = (body: CompanyFields) => this.write<Company>('POST', '/companies', body);
  updateCompany = (id: string, body: CompanyFields) => this.write<Company>('PUT', `/companies/${id}`, body);
  // Deleting a company, a person or a deal leaves its page at once, so nothing on screen reloads: it would ask for the deleted record.
  deleteCompany = (id: string) => this.send<void>('DELETE', `/companies/${id}`);
  setPrimaryContact = (id: string, personId: string) =>
    this.write<Company>('PUT', `/companies/${id}/primary-contact`, { personId });

  // ---- Import. Only the last step saves anything.
  importColumns = (file: File, sheet: string) => this.send<ImportFileInfo>('POST', '/import/companies/columns', form(file, { sheet }));
  previewImport = (file: File, choices: ImportChoices) => this.send<ImportReport>('POST', '/import/companies/preview', form(file, choices));
  confirmImport = (file: File, choices: ImportChoices, fileHash: string) => this.write<ImportReport>('POST', '/import/companies/confirm', form(file, { ...choices, fileHash }));
  /** A .csv with the rows that have errors. */
  importErrors = (file: File, choices: ImportChoices): Promise<Blob> =>
    firstValueFrom(this.http.post('/api/v1/import/companies/errors', form(file, choices), { responseType: 'blob' }));

  // ---- People
  people = (query: Query) => this.get<Paged<Person>>('/people', query);
  peopleTags = (query: Query = {}) => this.get<TagCount[]>('/people/tags', query);
  person = (id: string) => this.get<Person>(`/people/${id}`);
  createPerson = (body: PersonFields & { companyId: string | null }) => this.write<Person>('POST', '/people', body);
  updatePerson = (id: string, body: PersonFields) => this.write<Person>('PUT', `/people/${id}`, body);
  moveToCompany = (id: string, companyId: string) => this.write<Person>('PUT', `/people/${id}/company`, { companyId });
  removeFromCompany = (id: string) => this.write<Person>('DELETE', `/people/${id}/company`);
  deletePerson = (id: string) => this.send<void>('DELETE', `/people/${id}`);

  // ---- Both
  setStatus = (kind: RecordKind, id: string, status: number) => this.write('PUT', `/${kind}/${id}/status`, { status });
  setTags = (kind: RecordKind, id: string, tags: string[]) => this.write('PUT', `/${kind}/${id}/tags`, { tags });
  setDoNotContact = (kind: RecordKind, id: string, doNotContact: boolean) =>
    this.write('PUT', `/${kind}/${id}/do-not-contact`, { doNotContact });

  /** Null: nobody. */
  setInCharge = (kind: RecordKind, id: string, userId: string | null) => this.write('PUT', `/${kind}/${id}/in-charge`, { userId });
  // ---- Activities
  activities = (query: Query) => this.get<Paged<Activity>>('/activities', query);
  logActivity = (body: ActivityInput) => this.write<Activity>('POST', '/activities', body);
  logWithFollowUp = (body: ActivityInput & { followUpOn: string }) =>
    this.write<{ activity: Activity; followUp: TaskItem }>('POST', '/activities/with-follow-up', body);
  /** They asked not to be contacted: logs it, sets Do not contact and closes their follow-up reminders. */
  logOptOut = (body: Omit<ActivityInput, 'direction'> & { wholeCompany: boolean }) =>
    this.write<{ activity: Activity; closedFollowUps: number }>('POST', '/activities/opt-out', body);
  deleteActivity = (id: string) => this.write<void>('DELETE', `/activities/${id}`);

  // ---- Tasks
  tasks = (query: Query) => this.get<Paged<TaskItem>>('/tasks', query);
  createTask = (body: { title: string; dueOn: string | null; companyId?: string; personId?: string; dealId?: string; assignedToUserId?: string }) =>
    this.write<TaskItem>('POST', '/tasks', body);
  renameTask = (id: string, title: string) => this.write<TaskItem>('PUT', `/tasks/${id}/title`, { title });
  rescheduleTask = (id: string, dueOn: string | null) => this.write<TaskItem>('PUT', `/tasks/${id}/due-on`, { dueOn });
  assignTask = (id: string, userId: string) => this.write<TaskItem>('PUT', `/tasks/${id}/assigned-to`, { userId });
  completeTask = (id: string) => this.write<TaskItem>('POST', `/tasks/${id}/complete`);
  reopenTask = (id: string) => this.write<TaskItem>('POST', `/tasks/${id}/reopen`);
  deleteTask = (id: string) => this.write<void>('DELETE', `/tasks/${id}`);

  // ---- Deals
  deals = (query: Query) => this.get<Paged<Deal>>('/deals', query);
  board = (query: Query) => this.get<Board>('/deals/board', query);
  deal = (id: string) => this.get<Deal>(`/deals/${id}`);
  createDeal = (body: DealFields) => this.write<Deal>('POST', '/deals', body);
  updateDeal = (id: string, body: DealFields) => this.write<Deal>('PUT', `/deals/${id}`, body);
  moveDeal = (id: string, stage: number) => this.write<Deal>('PUT', `/deals/${id}/stage`, { stage });
  winDeal = (id: string) => this.write<Deal>('POST', `/deals/${id}/won`);
  loseDeal = (id: string, reason: string) => this.write<Deal>('POST', `/deals/${id}/lost`, { reason });
  reopenDeal = (id: string, stage: number) => this.write<Deal>('POST', `/deals/${id}/reopen`, { stage });
  deleteDeal = (id: string) => this.send<void>('DELETE', `/deals/${id}`);

  /** Loads what is on screen again, when something turned out to have changed elsewhere. */
  refresh = (): void => this.changes.update((n) => n + 1);

  private get<T>(path: string, query: Query = {}): Promise<T> {
    return firstValueFrom(this.http.get<T>(`/api/v1${path}`, { params: new HttpParams({ fromObject: query }) }));
  }

  private async write<T>(method: string, path: string, body?: unknown): Promise<T> {
    const result = await this.send<T>(method, path, body);
    this.changes.update((n) => n + 1);
    return result;
  }

  private send<T>(method: string, path: string, body?: unknown): Promise<T> {
    return firstValueFrom(this.http.request<T>(method, `/api/v1${path}`, { body }));
  }
}

export type RecordKind = 'companies' | 'people';

type ImportChoices = { sheet: string; mapping: string; extraTag: string };

function form(file: File, fields: Record<string, string>): FormData {
  const data = new FormData();
  data.append('file', file, file.name);
  for (const [name, value] of Object.entries(fields)) if (value) data.append(name, value);
  return data;
}
