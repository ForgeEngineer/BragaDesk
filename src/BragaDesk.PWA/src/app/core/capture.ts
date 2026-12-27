import { ActivityType, CaptureInput, CaptureProposal, Contact, Direction, OpenDeal } from './models';
import { parseMoney } from './money';

/** The proposal as the user edits it: every part has a checkbox. Money and dates stay as typed until it is saved. */
export interface CaptureForm {
  activity: { on: boolean; type: ActivityType; direction: Direction; summary: string; occurredOn: string; words: string | null };
  /** `who`: whose task it is. Missing: the user's own. '' while the text names a teammate and the user has not said who. */
  tasks: { on: boolean; title: string; dueOn: string; words: string | null; who?: string }[];
  /** Only when the text names a teammate: who is in charge from now on. KEEP: as it is. */
  inCharge?: string;
  /** `id`: a deal's, 'new', or '' while the user has to choose. `stage` 0: leave it as it is. */
  deal: DealForm | null;
  phone: { on: boolean; value: string } | null;
  email: { on: boolean; value: string } | null;
  optOut: { on: boolean; wholeCompany: boolean } | null;
}

export interface DealForm {
  on: boolean;
  id: string;
  title: string;
  value: string;
  valueWords: string | null;
  stage: number;
  expiresOn: string;
  words: string | null;
  /** The text asks for a deal. Otherwise there is only an amount to ask about, and the deal shows once that is ticked. */
  proposed: boolean;
  /** An amount that needs a tick of its own: nobody said it is the value, or it would replace the one the deal has. */
  offered: number | null;
  /** What the chosen deal is worth now. */
  current: number | null;
  /** The user wrote the value: it stays, whatever deal is chosen. */
  typed: boolean;
}

export type Who = { known: Contact } | { newPerson: string; newCompany: string; inCompany: Contact | null } | null;

export const KEEP = 'keep';
const unclear = (day: { on: string | null; words: string | null }): string | null => (day.on ? null : day.words);

/** `text` becomes the activity as it is: the user's own words. */
export function toForm(proposal: CaptureProposal, text: string, today: string): CaptureForm {
  const r = proposal.reading!;
  const asksWho = !!proposal.teammates?.length;
  const deal: DealForm | null = r.deal || r.askValue !== null ? {
    on: !!r.deal, id: 'new', title: r.deal?.title ?? '', value: '', valueWords: r.deal?.valueWords ?? null, stage: r.deal?.stage ?? 0,
    expiresOn: r.deal?.expires.on ?? '', words: r.deal ? unclear(r.deal.expires) : null, proposed: !!r.deal, offered: null, current: null, typed: false,
  } : null;
  if (deal) offerValue(deal, r, null);
  return {
    activity: { on: true, type: r.type, direction: r.direction, summary: text, occurredOn: r.when.on ?? (r.when.words ? '' : today), words: unclear(r.when) },
    tasks: r.tasks.map((t) => ({ on: true, title: t.title, dueOn: t.due.on ?? '', words: unclear(t.due), ...(asksWho ? { who: '' } : {}) })),
    ...(asksWho ? { inCharge: KEEP } : {}),
    deal,
    phone: r.phone ? { on: true, value: r.phone } : null,
    email: r.email ? { on: true, value: r.email } : null,
    optOut: r.asksNoContact ? { on: true, wholeCompany: true } : null,
  };
}

type Reading = NonNullable<CaptureProposal['reading']>;

/**
 * For the chosen deal, which is worth `current` now: a value the text states fills in, unless it would replace another one.
 * That, and an amount nobody called the value, is only offered.
 */
export function offerValue(deal: DealForm, reading: Pick<Reading, 'deal' | 'askValue'>, current: number | null): void {
  const stated = reading.deal?.value ?? null;
  const amount = stated ?? reading.askValue;
  const isSure = stated !== null && (current === null || current === stated);
  deal.current = current;
  deal.offered = isSure || amount === current ? null : amount;
  if (!deal.typed) deal.value = isSure ? String(stated) : '';
}

export const isTicked = (deal: DealForm): boolean => deal.on && deal.offered !== null && parseMoney(deal.value) === deal.offered;

/** Ticks or clears "Is this the deal value?". Without a deal in the text, the tick is what asks for one. */
export function tickValue(deal: DealForm, on: boolean): void {
  deal.value = on ? String(deal.offered) : '';
  deal.typed = false;
  deal.on = on || (deal.on && deal.proposed);
}

/** Which deal is meant: '' when only the user can tell. */
export function dealToChange(deal: { isUpdate: boolean; title: string }, open: readonly OpenDeal[]): string {
  const same = open.filter((d) => d.title.trim().toLowerCase() === deal.title.trim().toLowerCase());
  if (same.length === 1) return same[0].id;
  if (!deal.isUpdate || !open.length) return 'new';
  return open.length === 1 ? open[0].id : '';
}

/** What to send, or what is wrong by field. `rows`: which task each sent one is, because unticked ones are not sent. */
export function toInput(form: CaptureForm, who: Who, today: string): { errors: Record<string, string>; input: CaptureInput; rows: number[] } {
  const errors: Record<string, string> = {};
  const input: CaptureInput = { contact: {}, tasks: [] };
  const rows: number[] = [];

  if (!who) errors['who'] = 'Choose who this is about.';
  else if ('known' in who) {
    if (who.known.personId) input.contact.personId = who.known.personId;
    else input.contact.companyId = who.known.companyId!;
  } else {
    if (who.newPerson.trim()) input.contact.newPersonName = who.newPerson.trim();
    if (who.inCompany) input.contact.companyId = who.inCompany.companyId!;
    else if (who.newCompany.trim()) input.contact.newCompanyName = who.newCompany.trim();
    if (!who.newPerson.trim() && (who.inCompany || !who.newCompany.trim())) errors['contact.newPersonName'] = 'Write a name.';
  }

  const { activity, deal, optOut } = form;
  if (activity.on) {
    if (!activity.summary.trim()) errors['activity.summary'] = 'Write a few words about what happened.';
    if (!activity.occurredOn) errors['activity.occurredOn'] = 'Choose the day it happened.';
    input.activity = {
      type: activity.type,
      direction: activity.type === ActivityType.Note ? Direction.Internal : activity.direction,
      summary: activity.summary.trim(),
      ...(activity.occurredOn === today ? {} : { occurredOn: activity.occurredOn }),
    };
  }

  form.tasks.forEach((task, row) => {
    if (!task.on) return;
    if (!task.title.trim()) errors[`tasks.${row}.title`] = 'Write what to do.';
    if (task.who === '') errors[`tasks.${row}.assignedToUserId`] = 'Choose who does this.';
    input.tasks.push({ title: task.title.trim(), dueOn: task.dueOn || null, ...(task.who ? { assignedToUserId: task.who } : {}) });
    rows.push(row);
  });
  if (form.inCharge && form.inCharge !== KEEP) input.inCharge = { userId: form.inCharge === 'nobody' ? null : form.inCharge };

  if (deal?.on) {
    const value = parseMoney(deal.value);
    if (!deal.id) errors['deal.id'] = 'Choose the deal.';
    if (deal.id === 'new' && !deal.title.trim()) errors['deal.title'] = 'Write what the deal is about.';
    if (value === undefined) errors['deal.value'] = 'Write an amount like 4800 or 4,800.50.';
    input.deal = {
      ...(deal.id === 'new' ? { title: deal.title.trim() } : { id: deal.id }),
      ...(value === null || value === undefined ? {} : { value }),
      // Ticked, or written by hand: either way the user saw the old value next to it.
      ...(deal.id !== 'new' && typeof value === 'number' && deal.current !== null && value !== deal.current ? { changeValue: true } : {}),
      ...(deal.stage ? { stage: deal.stage } : {}),
      ...(deal.expiresOn ? { expiresOn: deal.expiresOn } : {}),
    };
  }

  for (const name of ['phone', 'email'] as const) {
    const field = form[name];
    if (!field?.on) continue;
    if (!field.value.trim()) errors[name] = name === 'phone' ? 'Write the phone number, or clear the box.' : 'Write the email address, or clear the box.';
    input[name] = field.value.trim();
  }
  if (optOut?.on) input.optOut = { wholeCompany: optOut.wholeCompany };

  if (!Object.keys(errors).length && !input.activity && !rows.length && !input.deal && !input.phone && !input.email && !input.optOut && !input.inCharge && who && 'known' in who) {
    errors['items'] = 'Nothing is ticked, so there is nothing to save.';
  }
  return { errors, input, rows };
}

/** The server's field names, with the row the user sees instead of the position in what was sent. */
export const fieldOf = (serverName: string, rows: readonly number[]): string =>
  serverName.replace(/^tasks\[(\d+)\]/, (_, n) => `tasks.${rows[Number(n)] ?? n}`);
