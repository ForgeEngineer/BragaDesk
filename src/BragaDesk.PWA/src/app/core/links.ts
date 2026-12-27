import { Company, Person } from './models';

/** An absolute http(s) address, or null. Anything else (javascript:, data:, mailto:…) never becomes a link. */
export function httpUrl(value: string | null | undefined): string | null {
  const trimmed = value?.trim();
  if (!trimmed || /\s/.test(trimmed)) return null;
  const withScheme = /^[a-z][a-z\d+.-]*:/i.test(trimmed) && !/^[\w.-]+:\d/.test(trimmed) ? trimmed : `https://${trimmed}`;
  try {
    const url = new URL(withScheme);
    return (url.protocol === 'http:' || url.protocol === 'https:') && url.hostname.includes('.') ? url.href : null;
  } catch {
    return null;
  }
}

export interface TextPart {
  text: string;
  href?: string;
}

/** Splits text into plain parts and http(s) links. Punctuation that ends a sentence stays outside the link. */
export function linkify(text: string): TextPart[] {
  const parts: TextPart[] = [];
  let last = 0;
  for (const match of text.matchAll(/https?:\/\/[^\s<>"']+/gi)) {
    const shown = match[0].replace(/[.,;:!?)\]]+$/, '');
    const href = httpUrl(shown);
    if (!href) continue;
    if (match.index > last) parts.push({ text: text.slice(last, match.index) });
    parts.push({ text: shown, href });
    last = match.index + shown.length;
  }
  if (last < text.length) parts.push({ text: text.slice(last) });
  return parts;
}

/** "704-555-0111 x12" -> "tel:7045550111;ext=12" */
export function telHref(phone: string): string {
  const [number, extension] = phone.split(/(?:ext\.?|x)\s*(?=\d+\s*$)/i);
  const digits = number.replace(/[^\d+]/g, '');
  return `tel:${digits}${extension ? `;ext=${extension.trim()}` : ''}`;
}

export const mailHref = (email: string): string => `mailto:${encodeURIComponent(email.trim()).replace(/%40/g, '@')}`;

/** Longer than this and Windows or the mail app may cut the link, and with it the text. */
export const MAILTO_MAX = 2000;

/** Opens a new email in the user's own mail app. Lines end with CR LF, as in RFC 6068. */
export function mailtoLink(to: string | null, subject: string, body: string): string {
  const query = [subject && `subject=${encodeURIComponent(subject)}`, body && `body=${encodeURIComponent(body.replace(/\r?\n/g, '\r\n'))}`].filter(Boolean).join('&');
  return `${to ? mailHref(to) : 'mailto:'}${query ? `?${query}` : ''}`;
}

export interface ContactMethod {
  href: string;
  value: string;
  /** Whose detail it is; the activity is logged on them. Missing: the company's own. */
  personId?: string;
  who: string;
}

export interface ContactMethods {
  phone: ContactMethod | null;
  email: ContactMethod | null;
  linkedIn: ContactMethod | null;
}

const method = (value: string | null, href: (v: string) => string | null, who: string, personId?: string): ContactMethod | null => {
  const target = value ? href(value) : null;
  return value && target ? { value, href: target, who, personId } : null;
};

/** The primary contact's details first, then the company's. A primary contact who is Do not contact is passed over. */
export function companyContact(company: Company): ContactMethods {
  const person = company.primaryContact?.doNotContact ? null : company.primaryContact;
  const pick = (own: string | null | undefined, fallback: string | null, href: (v: string) => string | null) =>
    (person && method(own ?? null, href, person.name, person.id)) || method(fallback, href, company.name);
  return {
    phone: pick(person?.phone, company.phone, telHref),
    email: pick(person?.email, company.email, mailHref),
    linkedIn: pick(person?.linkedInUrl, null, httpUrl),
  };
}

export function personContact(person: Person): ContactMethods {
  return {
    phone: method(person.phone, telHref, person.name, person.id),
    email: method(person.email, mailHref, person.name, person.id),
    linkedIn: method(person.linkedInUrl, httpUrl, person.name, person.id),
  };
}

/** This person's details first, then the company's own. */
export function contactAt(company: Company | null, person: Person | null): ContactMethods {
  const own = person && !person.effectiveDoNotContact ? personContact(person) : null;
  const theirs = company ? companyContact(company) : null;
  return {
    phone: own?.phone ?? theirs?.phone ?? null,
    email: own?.email ?? theirs?.email ?? null,
    linkedIn: own?.linkedIn ?? theirs?.linkedIn ?? null,
  };
}

/** Follows a link from code. `here`: a call or a mail app, which leaves this page as it is; otherwise in a new tab. */
export function openLink(href: string, here: boolean): void {
  const link = document.createElement('a');
  link.href = href;
  if (!here) Object.assign(link, { target: '_blank', rel: 'noopener noreferrer' });
  link.hidden = true;
  document.body.append(link);
  link.click();
  link.remove();
}

/** An address as people read it: no https://, www. or final slash. */
export const shortUrl = (url: string): string => url.replace(/^https?:\/\/(www\.)?/i, '').replace(/\/$/, '');
