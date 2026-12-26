import { addressGaps, listGaps } from './postal-address';

describe('addressGaps', () => {
  it.each([
    '12 Main St\nMapleton, NC 28000', '12 Main St, Mapleton, NC 28000-1234', '12 Main St Mapleton NC 28000', '12 main st\nmapleton nc 28000',
    'Pat & Co\nPO Box 12\nMapleton, North Carolina 28000\nUSA', '12345 Elm Ct\nNew York, NY 00000', '5 5th Ave, Suite 300, New York, New York 00000', '12 Main St\nMapleton\nNC\n28000',
  ])('finds nothing missing in %j', (address) => expect(addressGaps(address)).toEqual([]));

  it.each([
    ['12 Main St', ['city', 'state', 'ZIP code']],
    ['12345 Main St', ['city', 'state', 'ZIP code']],
    ['12 Elm Ct', ['city', 'state', 'ZIP code']],
    ['Pat & Co\n12 Main St', ['city', 'state', 'ZIP code']],
    ['12 Main St\nMapleton', ['state', 'ZIP code']],
    ['12 Main St\nMapleton, NC', ['ZIP code']],
    ['12 Main St\nMapleton 28000', ['state']],
    ['12 Main St\nNC 28000', ['city']],
  ])('%j', (address, gaps) => expect(addressGaps(address)).toEqual(gaps));

  it('says nothing about an empty one', () => expect(addressGaps('  ')).toEqual([]));
  it('puts them in words', () => expect([listGaps(['city', 'state', 'ZIP code']), listGaps(['state', 'ZIP code']), listGaps(['city'])]).toEqual(['city, state or ZIP code', 'state or ZIP code', 'city']));
});
