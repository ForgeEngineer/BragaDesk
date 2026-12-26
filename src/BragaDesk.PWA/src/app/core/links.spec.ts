import { APP_NAME } from '../app-info';
import { companyContact, contactAt, httpUrl, linkify, mailHref, mailtoLink, telHref } from './links';
import { Company, Person, PrimaryContact } from './models';
import { dependentsMessage, toProblem } from './problem';

const company = (more: Partial<Company>): Company =>
  ({ id: 'c', name: 'Acme', phone: null, email: null, primaryContact: null, ...more }) as Company;
const ana: PrimaryContact = { id: 'p', name: 'Ana', title: null, email: null, phone: '704-555-0100', linkedInUrl: 'linkedin.com/in/sample-ana', doNotContact: false };

describe('links', () => {
  it('only http and https addresses become links', () => {
    expect(httpUrl('acme.example')).toBe('https://acme.example/');
    expect(httpUrl('acme.example:8080/x')).toBe('https://acme.example:8080/x');
    expect(httpUrl('http://acme.example/a?b=1')).toBe('http://acme.example/a?b=1');
    for (const bad of ['javascript:alert(1)', 'JaVaScRiPt:alert(1)', 'data:text/html,x', 'file:///c:/x', 'mailto:a@b.example', 'two words.example', 'none', '', null]) {
      expect(httpUrl(bad)).toBeNull();
    }
  });

  it('finds addresses in a note and leaves the punctuation out', () => {
    expect(linkify('See https://a.example/x?y=1, then (http://b.example).\nEnd javascript:alert(1)')).toEqual([
      { text: 'See ' }, { text: 'https://a.example/x?y=1', href: 'https://a.example/x?y=1' }, { text: ', then (' },
      { text: 'http://b.example', href: 'http://b.example/' }, { text: ').\nEnd javascript:alert(1)' },
    ]);
    expect(linkify('no links')).toEqual([{ text: 'no links' }]);
  });

  it('phone and email links', () => {
    expect(telHref('(704) 555-0100')).toBe('tel:7045550100');
    expect(telHref('+1 704 555 0100 ext. 12')).toBe('tel:+17045550100;ext=12');
    expect(mailHref('a?cc=b@c.example')).toBe('mailto:a%3Fcc%3Db@c.example');
  });

  it('an email link keeps every character, ends lines with CR LF, and cannot be given other headers', () => {
    expect(mailtoLink('a@b.example', 'Q&A: 50%?', 'Hi,\n\n“Yes” + no\r\nBye')).toBe(
      'mailto:a@b.example?subject=Q%26A%3A%2050%25%3F&body=Hi%2C%0D%0A%0D%0A%E2%80%9CYes%E2%80%9D%20%2B%20no%0D%0ABye');
    expect(mailtoLink('a@b.example?bcc=c@d.example', '', '')).toBe('mailto:a@b.example%3Fbcc%3Dc@d.example');
    expect(mailtoLink(null, 'Hello', '')).toBe('mailto:?subject=Hello');
  });

  it('at a company: this person first, then the main contact, then the office; never one marked Do not contact', () => {
    const acme = company({ phone: '704-555-0111', email: 'office@acme.example', primaryContact: ana });
    const bo = { id: 'b', name: 'Bo', phone: null, email: 'bo@acme.example', linkedInUrl: null, effectiveDoNotContact: false } as Person;
    expect(contactAt(acme, bo)).toMatchObject({ email: { value: 'bo@acme.example', personId: 'b' }, phone: { personId: 'p' }, linkedIn: { personId: 'p' } });
    expect(contactAt(acme, { ...bo, effectiveDoNotContact: true }).email).toMatchObject({ value: 'office@acme.example' });
    expect(contactAt(null, bo).phone).toBeNull();
  });

  it('uses the main contact first, then the company, and passes over one marked Do not contact', () => {
    const both = companyContact(company({ phone: '704-555-0111', email: 'office@acme.example', primaryContact: ana }));
    expect(both.phone).toMatchObject({ value: '704-555-0100', personId: 'p' });
    expect(both.email).toMatchObject({ value: 'office@acme.example', personId: undefined });
    expect(both.linkedIn?.href).toBe('https://linkedin.com/in/sample-ana');
    const passed = companyContact(company({ phone: '704-555-0111', primaryContact: { ...ana, doNotContact: true } }));
    expect(passed.phone?.value).toBe('704-555-0111');
    expect(passed.linkedIn).toBeNull();
  });

  it('explains what still depends on a record', () => {
    const problem = { ...toProblem(null), dependents: { people: 3, openDeals: 1 } };
    expect(dependentsMessage('Acme', problem)).toContain('Acme still has 3 people and 1 open deal.');
  });
});

it('the app name is copied into the static files', async () => {
  const { readFileSync } = await import(['node', 'fs'].join(':')) // put together, so that the bundler leaves it alone;
  expect(readFileSync('src/index.html', 'utf8')).toContain(`<title>${APP_NAME}</title>`);
  expect(readFileSync('../../README.md', 'utf8').split(/\r?\n/)[0]).toBe(`# ${APP_NAME}`);
  expect(JSON.parse(readFileSync('public/manifest.webmanifest', 'utf8'))).toMatchObject({ name: APP_NAME, short_name: APP_NAME });
});
