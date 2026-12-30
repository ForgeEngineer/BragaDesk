import { ACTIVITY_LABELS, Activity, ActivityType, Direction } from './models';

/**
 * In a team: "Ana called Odette", "You called Odette", "Odette called you". `by`: "You", a teammate, or null when nobody knows
 * who it was, which is never guessed. `person`: who it was with, when that is not on the screen already.
 */
export function whoDid(a: Pick<Activity, 'type' | 'direction' | 'isImported'>, by: string | null, person: string | null = null): string {
  if (a.isImported) return 'Import';
  const label = ACTIVITY_LABELS[a.type];
  const isNote = a.type === ActivityType.Note;
  if (isNote || a.type === ActivityType.Meeting) {
    if (!by) return person ? `${label} ${isNote ? 'about' : 'with'} ${person}` : label;
    return isNote ? `${by} wrote a note${person ? ` about ${person}` : ''}` : `${by} met ${person ?? 'them'}`;
  }
  const inbound = a.direction === Direction.Inbound;
  if (!by) return `${label} ${inbound ? 'from' : 'to'} ${person ?? 'them'}`;
  const [who, whom] = inbound ? [person ?? 'They', by === 'You' ? 'you' : by] : [by, person];
  switch (a.type) {
    case ActivityType.Call:
      return `${who} called${whom ? ` ${whom}` : ''}`;
    case ActivityType.Email:
      return `${who} emailed${whom ? ` ${whom}` : ''}`;
    default:
      return `${who} wrote${whom ? ` to ${whom}` : ''} on LinkedIn`;
  }
}

/** "You do this", "Ana does this, from you", "Done by Ana". */
export function whoDoes(task: { isCompleted: boolean }, names: { does: string | null; gave: string | null; did: string | null }): string {
  if (task.isCompleted) return names.did ? `Done by ${lower(names.did)}` : 'Done';
  if (!names.does) return '';
  const given = names.gave && names.gave !== names.does ? `, from ${lower(names.gave)}` : '';
  return `${names.does} ${names.does === 'You' ? 'do' : 'does'} this${given}`;
}

/** "In charge: Ana", "In charge: you", "Nobody in charge". */
export const inChargeText = (name: string | null): string => (name ? `In charge: ${lower(name)}` : 'Nobody in charge');

/** Under a message on the timeline. `name`: who said so, in a team. */
export const noReplyText = (name: string | null): string => (name ? `No reply needed, marked by ${lower(name)}` : 'No reply needed');

const lower = (name: string): string => (name === 'You' ? 'you' : name);
