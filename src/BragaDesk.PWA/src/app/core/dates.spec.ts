import { addDays, daysBetween, dueLabel, formatInstant, fromLocalInput, toLocalInput, todayIn } from './dates';

const NY = 'America/New_York';

describe('dates in the account\'s time zone', () => {
  it('today is the account\'s day, not UTC\'s or the browser\'s', () => {
    const instant = new Date('2026-12-23T03:30:00Z');
    expect(todayIn(NY, instant)).toBe('2026-12-22');
    expect(todayIn('UTC', instant)).toBe('2026-12-23');
    expect(todayIn('Asia/Tokyo', new Date('2026-12-31T15:00:00Z'))).toBe('2027-01-01');
    expect(todayIn(NY, new Date('2026-12-22T05:00:00Z'))).toBe('2026-12-22'); // midnight exactly
    expect(todayIn(NY, new Date('2026-12-22T04:59:59Z'))).toBe('2026-12-21');
  });

  it('adds calendar days across months, leap years and daylight saving', () => {
    expect(addDays('2026-12-28', 7)).toBe('2027-01-04');
    expect(addDays('2028-02-28', 1)).toBe('2028-02-29');
    expect(addDays('2026-03-07', 2)).toBe('2026-03-09');
    expect(addDays('2026-03-01', -1)).toBe('2026-02-28');
    expect(daysBetween('2026-10-31', '2026-11-02')).toBe(2);
  });

  it('turns the account\'s clock into an instant and back, in winter and summer', () => {
    expect(fromLocalInput('2026-12-22T09:30', NY)).toBe('2026-12-22T14:30:00.000Z');
    expect(fromLocalInput('2026-07-01T09:30', NY)).toBe('2026-07-01T13:30:00.000Z');
    expect(toLocalInput(new Date('2026-07-01T13:30:00Z'), NY)).toBe('2026-07-01T09:30');
    expect(toLocalInput(new Date('2026-12-22T05:05:00Z'), NY)).toBe('2026-12-22T00:05');
    expect(fromLocalInput('', NY)).toBeNull();
    expect(fromLocalInput('2026-12-22', NY)).toBeNull();
  });

  it('is right on the days the clock changes', () => {
    expect(fromLocalInput('2026-03-08T01:30', NY)).toBe('2026-03-08T06:30:00.000Z');
    expect(fromLocalInput('2026-03-08T03:30', NY)).toBe('2026-03-08T07:30:00.000Z');
    expect(fromLocalInput('2026-11-01T00:30', NY)).toBe('2026-11-01T04:30:00.000Z');
    expect(fromLocalInput('2026-11-01T02:30', NY)).toBe('2026-11-01T07:30:00.000Z');
    expect(fromLocalInput('2026-03-29T01:30', 'Europe/Lisbon')).not.toBeNull(); // a time that never was
  });

  it('labels due dates', () => {
    const today = '2026-12-22';
    expect(dueLabel(null, today)).toEqual({ text: 'No date', urgent: false });
    expect(dueLabel('2026-12-20', today)).toEqual({ text: '2 days late', urgent: true });
    expect(dueLabel('2026-12-21', today)).toEqual({ text: '1 day late', urgent: true });
    expect(dueLabel('2026-12-22', today)).toEqual({ text: 'Today', urgent: true });
    expect(dueLabel('2026-12-23', today)).toEqual({ text: 'Tomorrow', urgent: false });
    expect(dueLabel('2026-12-29', today)).toEqual({ text: 'Tue, Dec 29', urgent: false });
    expect(dueLabel('2027-01-05', today)).toEqual({ text: 'Tue, Jan 5, 2027', urgent: false });
  });

  it('says when something happened by the account\'s clock', () => {
    const plain = (s: string) => s.replace(/\u202f/g, ' ');
    expect(plain(formatInstant('2026-12-23T03:15:00Z', NY, '2026-12-22'))).toBe('Today, 10:15 PM');
    expect(plain(formatInstant('2026-12-22T04:00:00Z', NY, '2026-12-22'))).toBe('Yesterday, 11:00 PM');
    expect(plain(formatInstant('2026-12-14T14:00:00Z', NY, '2026-12-22'))).toBe('Mon, Dec 14, 9:00 AM');
  });
});
