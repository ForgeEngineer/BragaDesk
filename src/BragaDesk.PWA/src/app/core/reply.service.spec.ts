import { ReplyNews } from './models';
import { answerSubject, countNews, newsText } from './reply.service';

const news = (change: Partial<ReplyNews>): ReplyNews => ({
  id: 'n', kind: 1, name: 'Odette', companyName: 'Cobblewick', companyId: 'c', personId: 'p', subject: 'Re: Hi', excerpt: 'secret words', occurredUtc: '', question: null,
  optedOut: false, addressFails: false, isSeen: false, ...change,
});

describe('messages from the mailbox', () => {
  it('says who and what in one sentence, never what they wrote', () => {
    expect(newsText(news({}))).toBe('Odette at Cobblewick replied');
    expect(newsText(news({ companyName: null }))).toBe('Odette replied');
    expect(newsText(news({ optedOut: true }))).toBe('Odette at Cobblewick said no thanks. Marked Do not contact.');
    expect(newsText(news({ kind: 3, addressFails: true }))).toBe("Your email to Odette at Cobblewick came back: this address doesn't work");
    expect(newsText(news({ kind: 3 }))).toBe("Your email to Odette at Cobblewick didn't arrive");
  });

  it('counts replies, and calls them messages when something else is among them', () => {
    expect(countNews([news({})])).toBe('1 new reply');
    expect(countNews([news({}), news({})])).toBe('2 new replies');
    expect(countNews([news({ kind: 3 })])).toBe('1 new message');
    expect(countNews([news({}), news({ kind: 3 })])).toBe('2 new messages');
  });

  it('puts "Re:" in front once', () => {
    expect(answerSubject('Your website')).toBe('Re: Your website');
    expect(answerSubject('RE: Your website')).toBe('RE: Your website');
    expect(answerSubject('')).toBe('Re:');
  });
});
