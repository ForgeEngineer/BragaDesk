import { ContactMethods } from '../core/links';
import { ActivityType, Reason, TodayReason } from '../core/models';
import { mainAction } from './today-actions';

const way = { href: 'x', value: 'x', who: 'Ana' };
const all: ContactMethods = { phone: way, email: way, linkedIn: way };
const none: ContactMethods = { phone: null, email: null, linkedIn: null };
it('answers an email in its own conversation, and corrects an address that fails', () => {
  const reason = { reason: Reason.Replied, text: '', dealId: null, taskId: null, taskDueOn: null, repliedBy: ActivityType.Email, replyId: 'r', excerpt: 'Hi' } as TodayReason;
  const none = { phone: null, email: null, linkedIn: null };
  expect(mainAction({ canContact: true, reasons: [reason] }, none)).toBe('reply');
  expect(mainAction({ canContact: false, reasons: [reason] }, none)).toBe('log');
  expect(mainAction({ canContact: true, reasons: [{ ...reason, reason: Reason.AddressFails, replyId: null }] }, none)).toBe('address');
});

const item = (reason: number, repliedBy: ActivityType | null = null, canContact = true) =>
  ({ canContact, reasons: [{ reason, text: '', dealId: null, taskId: null, taskDueOn: null, repliedBy, replyId: null, excerpt: null } as TodayReason] });

describe('the main action of an item', () => {
  it('fits the reason', () => {
    expect(mainAction(item(Reason.Replied, ActivityType.Email), all)).toEqual({ contact: ActivityType.Email });
    expect(mainAction(item(Reason.Replied, ActivityType.Meeting), all)).toEqual({ contact: ActivityType.Call });
    expect(mainAction(item(Reason.QuoteExpired), all)).toEqual({ contact: ActivityType.Call });
    expect(mainAction(item(Reason.TaskOverdue), all)).toBe('done');
    expect(mainAction(item(Reason.TaskDueToday), all)).toBe('done');
    expect(mainAction(item(Reason.DealWon), all)).toBe('deal');
    expect(mainAction(item(Reason.FollowUpDue), all)).toBe('write');
    expect(mainAction(item(Reason.DealNeedsAttention), all)).toBe('deal');
    expect(mainAction(item(Reason.NoReplyAfterAllAttempts), all)).toBe('later');
  });

  it('falls back to what is possible', () => {
    expect(mainAction(item(Reason.Replied, ActivityType.Email), { ...none, phone: way })).toEqual({ contact: ActivityType.Call });
    expect(mainAction(item(Reason.Replied), none)).toBe('log');
    expect(mainAction(item(Reason.QuoteExpired), none)).toBe('deal');
    expect(mainAction(item(Reason.FollowUpDue), { ...none, phone: way })).toEqual({ contact: ActivityType.Call });
    expect(mainAction(item(Reason.FollowUpDue), none)).toBe('log');
  });

  it('never contacts someone who may not be contacted', () => {
    for (const reason of Object.values(Reason)) {
      const action = mainAction(item(reason, ActivityType.Call, false), all);
      expect(typeof action === 'string' && action !== 'write', String(reason)).toBe(true);
    }
  });
});
