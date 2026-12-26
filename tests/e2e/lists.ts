import { Page } from '@playwright/test';
import { fileURLToPath } from 'node:url';

export const EXAMPLE_FILE = fileURLToPath(new URL('../../src/BragaDesk.PWA/public/help/import-example.xlsx', import.meta.url));
export const SHEETS_FILE = fileURLToPath(new URL('../../seed/maple-county-prospects.xlsx', import.meta.url));

/** A list with names of its own for the columns, and with everything that can go wrong. Invented. */
const LINES = [
  'Who we work for,First,Last,Cell,Contact mail,Web page,Remarks,Fax',
  'Tin Lantern Pottery,Ona,Marlowe,704-555-0121,ona@tinlantern.example,tinlantern.example,Wants a second kiln,704-555-0122',
  'Quiet Harbor Kayaks,Ben,Tully,704-555-0123,not an address,quietharbor.example,,',
  ',Nobody,Known,704-555-0124,,,The name of the company is missing,',
  'Tin Lantern Pottery,Ona,Marlowe,,,,Twice in the list,',
  'Plum Street Framing and Restoration of Very Old and Very Large Pictures,,,,,plumstreet.example,,',
];
export const STRANGE_FILE = { name: 'my customers 2026.csv', mimeType: 'text/csv', buffer: Buffer.from(LINES.join('\r\n')) };

type Files = Parameters<ReturnType<Page['locator']>['setInputFiles']>[0];
export const chooseFiles = (page: Page, files: Files): Promise<void> => page.locator('input[type=file]').setInputFiles(files);
export const column = (page: Page, name: string) => page.getByRole('combobox', { name: new RegExp(`^${name} `) });

/** Says what the columns of STRANGE_FILE are, as far as the app can't know. */
export async function matchStrange(page: Page): Promise<void> {
  await column(page, 'Who we work for').selectOption('Company');
  await column(page, 'Contact mail').selectOption('Person email');
}
