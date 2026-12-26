import { ReplyNews } from './models';
import { answerSubject, newsText } from './reply.service';

const news = (change: Partial<ReplyNews>): ReplyNews => ({
  id: 'n', kind: 1, name: 'Andrea', companyName: 'Cobblewick', companyId: 'c', personId: 'p', subject: 'Re: Hi', excerpt: 'secret words', occurredUtc: '', question: null,
  optedOut: false, addressFails: false, isSeen: false, ...change,
});

describe('messages from the mailbox', () => {
  it('says who and what in one sentence, never what they wrote', () => {
    expect(newsText(news({}))).toBe('Andrea at Cobblewick replied');
    expect(newsText(news({ companyName: null }))).toBe('Andrea replied');
    expect(newsText(news({ optedOut: true }))).toBe('Andrea at Cobblewick said no thanks. Marked Do not contact.');
    expect(newsText(news({ kind: 3, addressFails: true }))).toBe("Your email to Andrea at Cobblewick came back: this address doesn't work");
    expect(newsText(news({ kind: 3 }))).toBe("Your email to Andrea at Cobblewick didn't arrive");
  });

  it('puts "Re:" in front once', () => {
    expect(answerSubject('Your website')).toBe('Re: Your website');
    expect(answerSubject('RE: Your website')).toBe('RE: Your website');
    expect(answerSubject('')).toBe('Re:');
  });
});
