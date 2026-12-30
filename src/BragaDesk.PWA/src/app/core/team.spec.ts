import { TestBed } from '@angular/core/testing';
import { AccountService } from './account.service';
import { Api } from './api';
import { ConfirmService } from './confirm.service';
import { ContactGuardService } from './contact-guard.service';
import { ActivityType, Direction, Me } from './models';
import { inChargeText, noReplyText, whoDid, whoDoes } from './team';

const did = (type: ActivityType, direction: Direction, isImported = false) => ({ type, direction, isImported });
const { Outbound, Inbound, Internal } = Direction;

describe('who did it', () => {
  it('says it as a sentence, for a teammate and for the user', () => {
    expect(whoDid(did(ActivityType.Call, Outbound), 'Ana')).toBe('Ana called');
    expect(whoDid(did(ActivityType.Call, Outbound), 'You', 'Odette')).toBe('You called Odette');
    expect(whoDid(did(ActivityType.Email, Inbound), 'You', 'Odette')).toBe('Odette emailed you');
    expect(whoDid(did(ActivityType.Email, Inbound), 'Ana')).toBe('They emailed Ana');
    expect(whoDid(did(ActivityType.LinkedIn, Outbound), 'Ana', 'Odette')).toBe('Ana wrote to Odette on LinkedIn');
    expect(whoDid(did(ActivityType.LinkedIn, Outbound), 'Ana')).toBe('Ana wrote on LinkedIn');
    expect(whoDid(did(ActivityType.Meeting, Inbound), 'Ana', 'Odette')).toBe('Ana met Odette');
    expect(whoDid(did(ActivityType.Note, Internal), 'Ana', 'Odette')).toBe('Ana wrote a note about Odette');
  });

  it('never guesses: without a name it says only what happened', () => {
    expect(whoDid(did(ActivityType.Call, Outbound), null, 'Odette')).toBe('Call to Odette');
    expect(whoDid(did(ActivityType.Email, Inbound), null)).toBe('Email from them');
    expect(whoDid(did(ActivityType.Note, Internal), null)).toBe('Note');
    expect(whoDid(did(ActivityType.Meeting, Outbound), null, 'Odette')).toBe('Meeting with Odette');
    expect(whoDid(did(ActivityType.Note, Internal, true), null, 'Odette')).toBe('Import');
  });

  it('says whose task it is, and who gave it away', () => {
    const open = { isCompleted: false };
    expect(whoDoes(open, { does: 'You', gave: 'You', did: null })).toBe('You do this');
    expect(whoDoes(open, { does: 'Ana', gave: 'You', did: null })).toBe('Ana does this, from you');
    expect(whoDoes(open, { does: null, gave: null, did: null })).toBe('');
    expect(whoDoes({ isCompleted: true }, { does: 'You', gave: 'You', did: 'Ana' })).toBe('Done by Ana');
    expect(whoDoes({ isCompleted: true }, { does: 'You', gave: 'You', did: null })).toBe('Done');
    expect([noReplyText('You'), noReplyText('Ana'), noReplyText(null)]).toEqual(['No reply needed, marked by you', 'No reply needed, marked by Ana', 'No reply needed']);
    expect([inChargeText('You'), inChargeText('Ana'), inChargeText(null)]).toEqual(['In charge: you', 'In charge: Ana', 'Nobody in charge']);
  });
});

describe('the team changes', () => {
  const me = (more: Partial<Me> = {}): Me => ({
    userId: 'Sam', email: '', name: 'Sam', accountId: 'a', accountName: '', role: 'Owner', introductionSeen: true, gettingStartedHidden: true,
    team: [{ id: 'Sam', name: 'Sam' }], leftTeam: [], ...more,
  });
  let now: Me;
  let loaded = 0;
  const start = (): AccountService => {
    now = me();
    loaded = 0;
    TestBed.configureTestingModule({ providers: [{ provide: Api, useValue: { me: async () => structuredClone(now), refresh: () => loaded++ } }] });
    const account = TestBed.inject(AccountService);
    account.me.set(me());
    return account;
  };

  it('one becomes two and one again, without signing in again; the name of who left stays', async () => {
    const account = start();
    await account.lookAgain();
    expect([account.isTeam(), loaded]).toEqual([false, 0]); // nothing new, nothing loads
    now = me({ team: [{ id: 'Ana', name: 'Ana' }, { id: 'Sam', name: 'Sam' }] });
    await account.lookAgain();
    expect([account.isTeam(), account.nameOf('Ana'), loaded]).toEqual([true, 'Ana', 1]);
    now = me({ leftTeam: [{ id: 'Ana', name: 'Ana' }] });
    await account.lookAgain();
    expect([account.isTeam(), account.nameOf('Ana'), account.nameOf('Sam'), loaded]).toEqual([false, 'Ana', null, 2]);
    expect(account.team().map((t) => t.name)).toEqual(['You']); // and nothing can be given to them
  });

  it('a role counts at once', async () => {
    const account = start();
    expect(account.isManager()).toBe(true);
    now = me({ role: 'Member' });
    await account.lookAgain();
    expect(account.isManager()).toBe(false);
  });

  it('what was changed here in the meantime is not undone by an older answer', async () => {
    const account = start();
    const looking = account.lookAgain();
    account.me.update((m) => ({ ...m!, name: 'Samuel' }));
    await looking;
    expect(account.me()!.name).toBe('Samuel');
  });
});

describe('before somebody is contacted', () => {
  const me = (team: string[]): Me => ({
    userId: 'Sam', email: '', name: 'Sam', accountId: 'a', accountName: '', role: 'Owner', introductionSeen: true, gettingStartedHidden: true,
    team: team.map((name) => ({ id: name, name })),
  });
  let asked: unknown[];
  let answer: { text: string | null; seen: string | null };

  const start = (team: string[]): ContactGuardService => {
    asked = [];
    TestBed.configureTestingModule({ providers: [{ provide: Api, useValue: { checkContact: async (who: unknown) => (asked.push(who), answer) } }] });
    TestBed.inject(AccountService).me.set(me(team));
    return TestBed.inject(ContactGuardService);
  };
  const settled = () => new Promise((resolve) => setTimeout(resolve));

  it('with one user nothing is asked, and it happens at once', () => {
    let gone = 0;
    start(['Sam']).before({ companyId: 'c' }, () => gone++);
    expect([gone, asked.length]).toEqual([1, 0]);
    expect(TestBed.inject(AccountService).nameOf('Sam')).toBeNull();
  });

  it('with two, asks who, how and when; a yes is passed on, a no stops it', async () => {
    answer = { text: 'Ana called them yesterday.', seen: 'c:1' };
    const guard = start(['Ana', 'Sam']);
    const confirm = TestBed.inject(ConfirmService);
    const seen: unknown[] = [];
    for (const yes of [false, true]) {
      guard.before({ companyId: 'c', personId: null }, (s) => seen.push(s));
      await settled();
      expect(confirm.question()).toMatchObject({ title: 'Ana called them yesterday.', text: 'Contact them anyway?', danger: false });
      confirm.question()!.answer(yes);
      await settled();
    }
    expect(seen).toEqual(['c:1']);
    expect(asked).toEqual([{ companyId: 'c' }, { companyId: 'c' }]);
    expect(TestBed.inject(AccountService).team().map((t) => t.name)).toEqual(['You', 'Ana']);
  });

  it('with two and nothing to say, does not ask', async () => {
    answer = { text: null, seen: null };
    let gone = 0;
    start(['Ana', 'Sam']).before({ personId: 'p' }, () => gone++);
    await settled();
    expect([gone, TestBed.inject(ConfirmService).question()]).toEqual([1, null]);
  });
});
