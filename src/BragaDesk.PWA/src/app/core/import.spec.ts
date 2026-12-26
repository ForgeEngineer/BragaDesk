import { chosenColumns, listRows, many } from './import';
import { ImportRow } from './models';

const row = (company: string, people = 0, action: ImportRow['action'] = 1): ImportRow => ({ row: 2, company, people, action, reason: null, message: null });

describe('import', () => {
  it('names the first companies and counts the rest', () => {
    expect(listRows([row('Acme', 2), row('Old', 0, 2), row('Zenith', 1), row('Third')])).toBe('Acme (2 people), Zenith (1 person), Third');
    expect(listRows(Array.from({ length: 1203 }, () => row('A')))).toBe('A, A, A and 1,200 more');
    expect(listRows([row('Old', 0, 2)])).toBe('');
    expect(many(1, 'row', 'rows')).toBe('1 row');
  });

  it('sends a choice for every column of the sheet, and for no other', () => {
    const column = (index: number, suggested: number) => ({ index, name: '', example: null, suggested });
    expect(chosenColumns({ sheets: [], sheet: null, rows: 1, columns: [column(0, 1), column(2, 14)] }, { 2: 15, 7: 3 })).toEqual({ 0: 1, 2: 15 });
  });
});
