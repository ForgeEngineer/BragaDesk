import { BoardColumn, Deal } from '../core/models';
import { withMoved } from './deals';

const deal = (id: string, stage: number, value: number | null): Deal => ({ id, stage, value, isOpen: stage < 5 }) as Deal;
const column = (stage: number, ...deals: Deal[]): BoardColumn => ({
  stage, deals, count: deals.length, hasMore: false,
  total: deals.reduce((sum, d) => sum + (d.value ?? 0), 0), withoutValue: deals.filter((d) => d.value === null).length,
});

describe('moving a card before the server answers', () => {
  it('moves the card, its count and its value', () => {
    const moved = deal('a', 1, 0.1);
    const [from, to, other] = withMoved([column(1, moved, deal('b', 1, 0.2)), column(2, deal('c', 2, 100)), column(3)], moved, 2);
    expect([from.count, from.total, from.deals.map((d) => d.id)]).toEqual([1, 0.2, ['b']]);
    expect([to.count, to.total, to.deals.map((d) => d.id)]).toEqual([2, 100.1, ['a', 'c']]);
    expect(other.count).toBe(0);
  });

  it('a deal without a value changes who is missing one, never the total', () => {
    const moved = deal('a', 4, null);
    const [from, won] = withMoved([column(4, moved), column(5)], moved, 5);
    expect([from.withoutValue, from.total]).toEqual([0, 0]);
    expect([won.withoutValue, won.total, won.deals[0].isOpen]).toEqual([1, 0, false]);
  });
});
