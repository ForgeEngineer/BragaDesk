import { Injectable, inject, signal } from '@angular/core';
import { ContactGuardService } from './contact-guard.service';
import { ContactMethods, companyContact, contactAt, personContact } from './links';
import { LogService } from './log.service';
import { ActivityType, Company, Person } from './models';

/** Who a message is for. */
export interface MessageSubject {
  name: string;
  companyId?: string;
  /** Who can be addressed; empty for a person on their own. */
  people: { id: string; name: string }[];
  /** Chosen to begin with. */
  personId: string;
  contact(personId: string): ContactMethods;
  /** What the user was asked about a teammate before this opened. */
  seenContact?: string;
  /** Opens "What happened?", filled in. `observation`: what was in the message, to mark it as used when this is saved. */
  log(type: ActivityType, personId: string, summary: string, observation?: string): void;
}

/** An email that was not sent, to correct and try again. */
export interface UnsentEmail {
  subject: string;
  body: string;
  /** Why it was not sent; empty for an answer that starts here. */
  problem: string;
  /** The message of theirs that it answers. */
  answersId?: string;
  /** Its key, when it may still arrive at the server: with the same one it can't go out twice. */
  key?: string;
}

/** Opens the "Write message" panel, which the shell hosts. Nobody who is Do not contact gets this far. */
@Injectable({ providedIn: 'root' })
export class MessageService {
  private readonly logs = inject(LogService);
  private readonly guard = inject(ContactGuardService);
  readonly subject = signal<MessageSubject | null>(null);
  /** With a subject: open with this text instead of a template. */
  readonly unsent = signal<UnsentEmail | null>(null);

  forCompany(company: Company, options: { people?: Person[]; person?: Person | null; personId?: string; unsent?: UnsentEmail } = {}): void {
    const loaded = [...(options.person ? [options.person] : []), ...(options.people ?? [])];
    const primary = company.primaryContact;
    const people = [...loaded, ...(primary ? [primary] : [])]
      .filter((p, i, all) => !p.doNotContact && all.findIndex((x) => x.id === p.id) === i)
      .map((p) => ({ id: p.id, name: p.name }));
    const start = options.person?.id ?? options.personId ?? primary?.id;
    const personId = people.some((p) => p.id === start) ? start! : '';
    this.open({ companyId: company.id, personId }, options.unsent, {
      name: company.name,
      companyId: company.id,
      people,
      personId,
      contact: (id) => {
        const person = loaded.find((p) => p.id === id);
        return person ? contactAt(company, person) : companyContact(company);
      },
      log: (type, personId, summary, usedObservation) =>
        this.logs.forCompany(company, { type, personId, summary, usedObservation, people: loaded.length ? loaded : undefined }),
    });
  }

  forPerson(person: Person, unsent?: UnsentEmail): void {
    this.open({ personId: person.id }, unsent, {
      name: person.name,
      people: [],
      personId: person.id,
      contact: () => personContact(person),
      log: (type, _, summary, usedObservation) => this.logs.forPerson(person, type, summary, usedObservation),
    });
  }

  /** A message that comes back because it was not sent was asked about before, and Send asks again. */
  private open(who: { companyId?: string; personId: string }, unsent: UnsentEmail | undefined, subject: MessageSubject): void {
    const show = (seenContact?: string): void => {
      this.unsent.set(unsent ?? null);
      this.subject.set({ ...subject, seenContact });
    };
    if (unsent?.problem) show();
    else this.guard.before({ ...who, answersId: unsent?.answersId }, show);
  }
  /** Closed while it was being sent, and it was not sent. */
  reopen(subject: MessageSubject, personId: string, unsent: UnsentEmail): void {
    this.unsent.set(unsent);
    this.subject.set({ ...subject, personId });
  }

  close(): void {
    this.subject.set(null);
  }
}
