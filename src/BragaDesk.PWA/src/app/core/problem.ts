import { HttpErrorResponse } from '@angular/common/http';

/** A failed call in words a person can act on. */
export interface Problem {
  status: number;
  code: string;
  message: string;
  /** Messages by field name, from validation. */
  fields: Record<string, string>;
  dependents?: { people?: number; openDeals?: number };
  /** For `emailed_recently`: what a yes is about, whether a teammate is part of it, and when the user's own email was, if that is. */
  seen?: string;
  team?: boolean;
  when?: string | null;
}

const UNREACHABLE = "Can't reach the server right now. Check that it is running, then try again.";
const UNEXPECTED = 'Something went wrong on our side. Please try again.';

export function toProblem(error: unknown): Problem {
  if (!(error instanceof HttpErrorResponse)) {
    return { status: -1, code: 'unexpected', message: UNEXPECTED, fields: {} };
  }

  const body = (typeof error.error === 'object' && error.error) || {};
  const fields = Object.fromEntries(
    Object.entries((body.errors ?? {}) as Record<string, string[]>).map(([name, messages]) => [name, messages.join(' ')]),
  );
  const known = typeof body.code === 'string';
  const message = known && body.detail ? body.detail : isUnreachable(error) ? UNREACHABLE : UNEXPECTED;
  return { status: error.status, code: known ? body.code : 'unexpected', message, fields, dependents: body.dependents, seen: body.seen, team: body.team, when: body.when };
}

/** No answer at all, or a proxy saying the API gave none. */
export const isUnreachable = (error: unknown): boolean =>
  error instanceof HttpErrorResponse && (error.status === 0 || error.status === 502 || error.status === 503 || error.status === 504);

const count = (n: number, one: string, many: string): string => `${n} ${n === 1 ? one : many}`;

/** "Acme still has 3 people and 1 open deal. …" */
export function dependentsMessage(name: string, problem: Problem): string {
  const { people = 0, openDeals = 0 } = problem.dependents ?? {};
  const has = [
    ...(people ? [count(people, 'person', 'people')] : []),
    ...(openDeals ? [count(openDeals, 'open deal', 'open deals')] : []),
  ].join(' and ');
  if (!has) return problem.message;
  const todo = [
    ...(people ? ['delete the people or move them to another company'] : []),
    ...(openDeals ? ['close the open deals (mark them won or lost)'] : []),
  ].join(', and ');
  return `${name} still has ${has}. First ${todo}. Then you can delete ${name}.`;
}
