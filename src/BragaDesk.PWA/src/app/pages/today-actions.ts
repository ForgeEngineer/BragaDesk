import { ContactMethods } from '../core/links';
import { ActivityType, Reason, TodayItem } from '../core/models';

/** The one button that stands out on an item. */
export type MainAction = 'done' | 'write' | 'deal' | 'later' | 'log' | 'reply' | 'address' | { contact: ActivityType };

/**
 * The action that fits the reason: answer the way they wrote, talk about an expired quote, finish a task, plan the first
 * step of a won deal… Falls back to what is possible, and never contacts anyone who may not be contacted.
 */
export function mainAction(item: Pick<TodayItem, 'reasons' | 'canContact'>, methods: ContactMethods): MainAction {
  const { reason, repliedBy, replyId } = item.reasons[0];
  const ways: [ActivityType, boolean][] = [
    [ActivityType.Call, !!methods.phone],
    [ActivityType.Email, !!methods.email],
    [ActivityType.LinkedIn, !!methods.linkedIn],
  ];
  const possible = item.canContact ? ways.filter(([, has]) => has).map(([type]) => type) : [];
  const talk = (preferred: ActivityType | null = null): MainAction | null =>
    possible.length ? { contact: preferred && possible.includes(preferred) ? preferred : possible[0] } : null;

  switch (reason) {
    case Reason.TaskOverdue:
    case Reason.TaskDueToday:
      return 'done';
    case Reason.Replied:
      return replyId && item.canContact ? 'reply' : talk(repliedBy) ?? 'log';
    case Reason.AddressFails:
      return 'address';
    case Reason.QuoteExpired:
      return talk() ?? 'deal';
    case Reason.DealWon:
    case Reason.DealNeedsAttention:
      return 'deal';
    case Reason.FollowUpDue:
      return possible.includes(ActivityType.Email) || possible.includes(ActivityType.LinkedIn) ? 'write' : talk() ?? 'log';
    case Reason.NoReplyAfterAllAttempts:
      return 'later';
    default:
      return 'log';
  }
}
