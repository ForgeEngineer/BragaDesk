import { distanceText } from './distance';
import { zipIn } from './postal-address';

describe('distances', () => {
  it('are said in words, and not at all when they are not known', () => {
    expect([14, 1, 0, 1291, null, undefined].map(distanceText)).toEqual(['about 14 miles', 'about 1 mile', 'in the same area', 'about 1,291 miles', '', '']);
  });

  it('the ZIP code of the postal address can be suggested, never the number of a house', () => {
    expect(zipIn('12345 Main St\nMapleton, NC 28000')).toBe('28000');
    expect(zipIn('12345 Main St, Mapleton, NC 28001-1234\nUSA')).toBe('28001-1234');
    expect(zipIn('PO Box 28000\nMapleton, NC 00000')).toBe('00000');
    expect(zipIn('12345 Main St\nMapleton, NC')).toBe('');
    expect(zipIn('')).toBe('');
  });
});
