/**
 * Dates in the ACCOUNT's time zone, never the browser's. Calendar dates are 'YYYY-MM-DD' strings (the API's
 * DateOnly), which also compare correctly as text.
 */

interface Parts {
  year: number;
  month: number;
  day: number;
  hour: number;
  minute: number;
}

const pad = (n: number, length = 2): string => String(n).padStart(length, '0');

function partsIn(timeZone: string, instant: Date): Parts {
  const format = new Intl.DateTimeFormat('en-US', {
    timeZone,
    hourCycle: 'h23',
    year: 'numeric',
    month: 'numeric',
    day: 'numeric',
    hour: 'numeric',
    minute: 'numeric',
  });
  const found = Object.fromEntries(format.formatToParts(instant).map((p) => [p.type, Number(p.value)]));
  return found as unknown as Parts;
}

const dateOf = (p: Parts): string => `${pad(p.year, 4)}-${pad(p.month)}-${pad(p.day)}`;

export const todayIn = (timeZone: string, now: Date): string => dateOf(partsIn(timeZone, now));

/** Calendar arithmetic only: a day is a day, whatever daylight saving does. */
export function addDays(date: string, days: number): string {
  const [y, m, d] = date.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d + days)).toISOString().slice(0, 10);
}

export function daysBetween(from: string, to: string): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000);
}

/** A UTC instant as the value of <input type="datetime-local">, showing the account's clock. */
export function toLocalInput(utc: Date, timeZone: string): string {
  const p = partsIn(timeZone, utc);
  return `${dateOf(p)}T${pad(p.hour)}:${pad(p.minute)}`;
}

/** The other way: what the account's clock showed, as a UTC instant. Null when it isn't a complete date and time. */
export function fromLocalInput(local: string, timeZone: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(local);
  if (!match) return null;
  const [, y, m, d, h, min] = match.map(Number);
  const wall = Date.UTC(y, m - 1, d, h, min);
  // The offset depends on the instant we are looking for, so guess once and correct once (daylight saving).
  const offsetAt = (instant: number): number => {
    const p = partsIn(timeZone, new Date(instant));
    return Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute) - instant;
  };
  const guess = wall - offsetAt(wall);
  return new Date(wall - offsetAt(guess)).toISOString();
}

export function formatDate(date: string, today: string): string {
  const [y, m, d] = date.split('-').map(Number);
  return new Intl.DateTimeFormat('en-US', {
    timeZone: 'UTC',
    weekday: 'short',
    month: 'short',
    day: 'numeric',
    ...(date.slice(0, 4) === today.slice(0, 4) ? {} : { year: 'numeric' }),
  }).format(Date.UTC(y, m - 1, d));
}

export interface DueLabel {
  text: string;
  urgent: boolean;
}

export function dueLabel(dueOn: string | null, today: string): DueLabel {
  if (!dueOn) return { text: 'No date', urgent: false };
  const days = daysBetween(today, dueOn);
  if (days < -1) return { text: `${-days} days late`, urgent: true };
  if (days === -1) return { text: '1 day late', urgent: true };
  if (days === 0) return { text: 'Today', urgent: true };
  if (days === 1) return { text: 'Tomorrow', urgent: false };
  return { text: formatDate(dueOn, today), urgent: false };
}

/** When a quote runs out: "Expires Tue, Dec 29", "Expires today", "Expired Mon, Dec 14". */
export function expiryLabel(expiresOn: string, today: string): DueLabel {
  const days = daysBetween(today, expiresOn);
  if (days < 0) return { text: `Expired ${formatDate(expiresOn, today)}`, urgent: true };
  if (days === 0) return { text: 'Expires today', urgent: true };
  return { text: days === 1 ? 'Expires tomorrow' : `Expires ${formatDate(expiresOn, today)}`, urgent: false };
}

/** A day as a heading: "Today", "Yesterday", "Mon, Dec 14". */
export function dayHeading(date: string, today: string): string {
  const days = daysBetween(date, today);
  return days === 0 ? 'Today' : days === 1 ? 'Yesterday' : formatDate(date, today);
}

export const formatTime = (utc: string, timeZone: string): string =>
  new Intl.DateTimeFormat('en-US', { timeZone, hour: 'numeric', minute: '2-digit' }).format(new Date(utc));

/** "just now", "2 minutes ago", "3 hours ago"; after a day, the day and time. */
export function ago(utc: string, now: number, timeZone: string, today: string): string {
  const minutes = Math.floor((now - Date.parse(utc)) / 60_000);
  if (minutes < 1) return 'just now';
  if (minutes < 60) return minutes === 1 ? '1 minute ago' : `${minutes} minutes ago`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return hours === 1 ? '1 hour ago' : `${hours} hours ago`;
  return formatInstant(utc, timeZone, today);
}

/** When something happened: "Today, 2:15 PM", "Yesterday, 9:00 AM", "Mon, Dec 14, 9:00 AM". */
export function formatInstant(utc: string, timeZone: string, today: string): string {
  return `${dayHeading(todayIn(timeZone, new Date(utc)), today)}, ${formatTime(utc, timeZone)}`;
}
