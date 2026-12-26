import { Injectable, signal } from '@angular/core';
import { ActivityType, Company, Contact, Deal, Person } from './models';

/** Who the "What happened?" panel is about. */
export interface LogSubject {
  name: string;
  companyId?: string;
  personId?: string;
  dealId?: string;
  dealTitle?: string;
  /** The person's own name, when `name` is not theirs. */
  personName?: string;
  doNotContact: boolean;
  /** People of the company who can be picked. */
  people: { id: string; name: string; doNotContact: boolean }[];
  /** Null until the user says what it was: known only when they came from a Call, Email or LinkedIn button. */
  type: ActivityType | null;
  /** The company's name, when there is one. */
  companyName?: string;
  /** What to start the text with. */
  summary?: string;
  /** What the message being logged said about them. */
  usedObservation?: string;
  /** From "What happened?" when the AI could not help. */
  capture?: {
    /** Why the normal form is here. */
    note: string;
    /** The text as it is now, so that closing loses nothing. */
    keep(text: string): void;
    saved(): void;
  };
}

@Injectable({ providedIn: 'root' })
export class LogService {
  readonly subject = signal<LogSubject | null>(null);

  forCompany(company: Company, options: { type?: ActivityType; personId?: string; people?: Person[]; summary?: string; usedObservation?: string } = {}): void {
    const primary = company.primaryContact;
    this.subject.set({
      name: company.name,
      companyId: company.id,
      personId: options.personId,
      doNotContact: company.doNotContact,
      people: options.people ?? (primary ? [primary] : []),
      companyName: company.name,
      summary: options.summary,
      usedObservation: options.usedObservation,
      type: options.type ?? null,
    });
  }

  forPerson(person: Person, type: ActivityType | null = null, summary?: string, usedObservation?: string): void {
    this.subject.set({
      name: person.name,
      personName: person.name,
      companyId: person.companyId ?? undefined,
      personId: person.id,
      doNotContact: person.effectiveDoNotContact,
      people: [],
      type,
      companyName: person.companyName ?? undefined,
      summary,
      usedObservation,
    });
  }

  /** `company` and `person` are the deal's own, when they could be loaded: they say who is Do not contact. */
  forDeal(deal: Deal, company: Company | null, person: Person | null, how: { type?: ActivityType; personId?: string } = {}): void {
    const people = [person, company?.primaryContact].filter((p) => !!p).map((p) => ({ id: p.id, name: p.name, doNotContact: p.doNotContact }));
    this.subject.set({
      name: [company?.name ?? person?.name, deal.title].filter(Boolean).join(' · '),
      companyId: company?.id,
      personId: how.personId ?? person?.id,
      dealId: deal.id,
      dealTitle: deal.title,
      personName: person?.name,
      companyName: company?.name,
      doNotContact: !!company?.doNotContact || !!person?.effectiveDoNotContact,
      people: company ? people.filter((p, i) => people.findIndex((x) => x.id === p.id) === i) : [],
      type: how.type ?? null,
    });
  }

  /** The normal form, with the text already in it. Without a contact it asks for one. */
  forText(text: string, contact: Contact | null, capture: NonNullable<LogSubject['capture']>): void {
    this.subject.set({
      name: contact?.personName ?? contact?.companyName ?? '',
      companyId: contact?.companyId ?? undefined,
      personId: contact?.personId ?? undefined,
      personName: contact?.personName ?? undefined,
      companyName: contact?.companyName ?? undefined,
      doNotContact: !!contact?.doNotContact,
      people: [],
      type: null,
      summary: text,
      capture,
    });
  }

  close(): void {
    this.subject.set(null);
  }
}
