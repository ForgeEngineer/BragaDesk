import { ImportField, ImportFileInfo, ImportRow } from './models';

/** Why a row is not added, in the order they are shown. The codes are the API's. */
export const REASONS = [
  { reason: 'invalid_row', title: 'Rows with errors' },
  { reason: 'already_exists', title: 'Already in your list' },
  { reason: 'duplicate_in_file', title: 'More than once in this file' },
  { reason: 'previously_deleted', title: 'Deleted by you before' },
];

export const many = (n: number, one: string, more: string): string => `${n.toLocaleString('en-US')} ${n === 1 ? one : more}`;

/** What is sent for the columns: only those of this sheet. */
export const chosenColumns = (info: ImportFileInfo, fields: Record<number, ImportField>): Record<number, ImportField> =>
  Object.fromEntries(info.columns.map((c) => [c.index, fields[c.index] ?? c.suggested]));

/** "Acme (2 people), Zenith and 10 more": enough to see that the right column became the company. */
export function listRows(rows: ImportRow[], most = 3): string {
  const added = rows.filter((r) => r.action === 1);
  const names = added.slice(0, most).map((r) => (r.people ? `${r.company} (${many(r.people, 'person', 'people')})` : `${r.company}`));
  const rest = added.length - names.length;
  return names.join(', ') + (rest ? ` and ${rest.toLocaleString('en-US')} more` : '');
}
