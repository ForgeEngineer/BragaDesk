import { formatMoney, parseMoney } from './money';

describe('money', () => {
  it('shows cents only when there are some', () => {
    expect([0, 4800, 1200.5, 1234567.89].map(formatMoney)).toEqual(['$0', '$4,800', '$1,200.50', '$1,234,567.89']);
  });

  it('reads amounts as people write them', () => {
    expect(['4800', '$4,800.50', ' $ 12 ', '0', '1,234,567'].map(parseMoney)).toEqual([4800, 4800.5, 12, 0, 1234567]);
    expect(['', '  ', '$'].map(parseMoney)).toEqual([null, null, null]);
  });

  it('never guesses', () => {
    for (const bad of ['abc', '4.800', '12,5', '1,23', '-5', '1e3', '5k', '1.234', '4 800']) expect(parseMoney(bad)).toBeUndefined();
  });
});
