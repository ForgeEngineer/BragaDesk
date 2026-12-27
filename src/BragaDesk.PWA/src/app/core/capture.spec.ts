import { CaptureForm, Who, dealToChange, fieldOf, isTicked, offerValue, tickValue, toForm, toInput } from './capture';
import { CaptureProposal, Contact } from './models';

const TODAY = '2026-12-23';
const mike: Contact = { personId: 'p1', companyId: 'c1', personName: 'Mike Johnson', companyName: 'Acme', doNotContact: false };
const acme: Contact = { ...mike, personId: null, personName: null };
const none = { on: null, words: null };
const proposal = (reading: Partial<NonNullable<CaptureProposal['reading']>> = {}): CaptureProposal => ({
  otherCustomers: [],
  contact: { state: 1, options: [mike], newPersonName: null, newCompanyName: null, newInCompany: null, mentions: null },
  reading: {
    type: 1, direction: 1, when: none, phone: null, email: null, asksNoContact: false, askValue: null,
    tasks: [{ title: 'Send quote', due: { on: '2026-12-25', words: 'by Friday' } }],
    deal: { isUpdate: false, title: 'Roof repair', value: 4800, valueWords: '$4,800', stage: null, expires: none },
    ...reading,
  },
});
const form = (reading = {}): CaptureForm => toForm(proposal(reading), 'my own words', TODAY);
const known: Who = { known: mike };

describe('capture', () => {
  it('keeps my words, and asks only about a day it could not work out', () => {
    const plain = form();
    expect(plain.activity).toMatchObject({ summary: 'my own words', occurredOn: TODAY, words: null });
    expect(plain.tasks[0]).toMatchObject({ dueOn: '2026-12-25', words: null });
    const vague = form({ when: { on: null, words: 'the other day' }, tasks: [{ title: 'Call', due: { on: null, words: 'soon' } }] });
    expect(vague.activity).toMatchObject({ occurredOn: '', words: 'the other day' });
    expect(vague.tasks[0]).toMatchObject({ dueOn: '', words: 'soon' });
    expect(toInput(vague, known, TODAY).errors).toEqual({ 'activity.occurredOn': 'Choose the day it happened.' });
  });

  it('sends only what is ticked, as edited', () => {
    const f = form({ phone: '704-555-0142', tasks: [{ title: 'A', due: none }, { title: 'B', due: none }] });
    f.tasks[0].on = false;
    f.deal!.value = '5,000';
    f.phone!.on = false;
    const { errors, input, rows } = toInput(f, known, TODAY);
    expect(errors).toEqual({});
    expect(input).toEqual({
      contact: { personId: 'p1' },
      activity: { type: 1, direction: 1, summary: 'my own words' },
      tasks: [{ title: 'B', dueOn: null }],
      deal: { title: 'Roof repair', value: 5000 },
    });
    expect(fieldOf('tasks[0].title', rows)).toBe('tasks.1.title');
    expect(fieldOf('deal.value', rows)).toBe('deal.value');
  });

  it('a text that names a teammate gives them nothing: the user has to say who does it', () => {
    const f = toForm({ ...proposal(), teammates: ['ana'] }, 'Ana sends the quote by Friday', TODAY);
    expect(f.tasks[0].who).toBe('');
    expect(toInput(f, known, TODAY).errors).toEqual({ 'tasks.0.assignedToUserId': 'Choose who does this.' });
    expect(toInput(f, known, TODAY).input.inCharge).toBeUndefined();
    f.tasks[0].who = 'ana';
    f.inCharge = 'nobody';
    expect(toInput(f, known, TODAY)).toMatchObject({ errors: {}, input: { tasks: [{ title: 'Send quote', assignedToUserId: 'ana' }], inCharge: { userId: null } } });
    expect(form().tasks[0].who).toBeUndefined();
  });

  it('says who it is about', () => {
    const contact = (who: Who) => toInput(form(), who, TODAY).input.contact;
    expect(contact({ known: acme })).toEqual({ companyId: 'c1' });
    expect(contact({ newPerson: ' Ana ', newCompany: 'Beta', inCompany: null })).toEqual({ newPersonName: 'Ana', newCompanyName: 'Beta' });
    expect(contact({ newPerson: '', newCompany: 'Beta', inCompany: null })).toEqual({ newCompanyName: 'Beta' });
    expect(contact({ newPerson: 'Ana', newCompany: 'ignored', inCompany: acme })).toEqual({ newPersonName: 'Ana', companyId: 'c1' });
    expect(toInput(form(), null, TODAY).errors).toHaveProperty('who');
    expect(toInput(form(), { newPerson: ' ', newCompany: '', inCompany: null }, TODAY).errors).toHaveProperty('contact.newPersonName');
  });

  describe('the value of a deal', () => {
    const deal = (value: number | null) => ({ isUpdate: false, title: 'Roof', value, valueWords: null, stage: null, expires: none });
    const sent = (f: CaptureForm) => toInput(f, known, TODAY).input.deal;

    it('asks, unticked, about an amount nobody called the value', () => {
      const f = form({ deal: deal(null), askValue: 4800 });
      expect(f.deal).toMatchObject({ on: true, value: '', offered: 4800 });
      expect(isTicked(f.deal!)).toBe(false);
      expect(sent(f)).toEqual({ title: 'Roof' });
      tickValue(f.deal!, true);
      expect(isTicked(f.deal!)).toBe(true);
      expect(sent(f)).toEqual({ title: 'Roof', value: 4800 });
      tickValue(f.deal!, false);
      expect(sent(f)).toEqual({ title: 'Roof' });
    });

    it('without a deal in the text, the tick asks for one', () => {
      const f = form({ deal: null, askValue: 4800 });
      expect(f.deal).toMatchObject({ on: false, proposed: false, offered: 4800 });
      expect(sent(f)).toBeUndefined();
      tickValue(f.deal!, true);
      expect(toInput(f, known, TODAY).errors).toHaveProperty('deal.title');
      tickValue(f.deal!, false);
      expect(sent(f)).toBeUndefined();
    });

    it('replaces the value of a deal only when ticked or written by hand', () => {
      const reading = { deal: deal(2000), askValue: null };
      const f = form(reading);
      f.deal!.id = 'd1';
      offerValue(f.deal!, reading, 9500);
      expect(f.deal).toMatchObject({ value: '', offered: 2000, current: 9500 });
      expect(sent(f)).toEqual({ id: 'd1' });
      tickValue(f.deal!, true);
      expect(sent(f)).toEqual({ id: 'd1', value: 2000, changeValue: true });

      Object.assign(f.deal!, { value: '8,000', typed: true });
      expect(isTicked(f.deal!)).toBe(false);
      expect(sent(f)).toEqual({ id: 'd1', value: 8000, changeValue: true });
      offerValue(f.deal!, reading, null); // another deal: what I wrote stays
      expect(f.deal!.value).toBe('8,000');
    });

    it('has nothing to ask when the deal has no value yet, or has the same one', () => {
      const reading = { deal: deal(2000), askValue: null };
      const f = form(reading);
      for (const current of [null, 2000]) {
        offerValue(f.deal!, reading, current);
        expect(f.deal).toMatchObject({ value: '2000', offered: null });
      }
    });
  });

  it('refuses an amount it would have to guess, and an empty save', () => {
    const f = form();
    f.deal!.value = '4.800';
    expect(toInput(f, known, TODAY).errors).toHaveProperty('deal.value');
    f.activity.on = f.tasks[0].on = f.deal!.on = false;
    expect(toInput(f, known, TODAY).errors).toHaveProperty('items');
    expect(toInput(f, { newPerson: 'Ana', newCompany: '', inCompany: null }, TODAY).errors).toEqual({});
  });

  it('changes a deal only when it is clear which one', () => {
    const roof = { id: 'd1', title: 'Roof repair', stage: 1, value: 4000, expiresOn: null };
    const deck = { ...roof, id: 'd2', title: 'Deck' };
    expect(dealToChange({ isUpdate: true, title: '' }, [])).toBe('new');
    expect(dealToChange({ isUpdate: true, title: '' }, [roof])).toBe('d1');
    expect(dealToChange({ isUpdate: true, title: 'Quote' }, [roof, deck])).toBe('');
    expect(dealToChange({ isUpdate: false, title: 'roof repair ' }, [roof, deck])).toBe('d1');
    expect(dealToChange({ isUpdate: false, title: 'Fence' }, [roof])).toBe('new');
    const f = form();
    Object.assign(f.deal!, { id: 'd1', value: '', stage: 5 });
    expect(toInput(f, known, TODAY).input.deal).toEqual({ id: 'd1', stage: 5 });
    f.deal!.id = '';
    expect(toInput(f, known, TODAY).errors).toHaveProperty('deal.id');
  });
});
