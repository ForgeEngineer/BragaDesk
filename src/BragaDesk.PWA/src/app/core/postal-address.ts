const CODES =
  'AL AK AZ AR CA CO CT DE DC FL GA HI ID IL IN IA KS KY LA ME MD MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC SD TN TX UT VT VA WA WV WI WY PR';
const NAMES =
  'Alabama|Alaska|Arizona|Arkansas|California|Colorado|Connecticut|Delaware|District of Columbia|Florida|Georgia|Hawaii|Idaho|Illinois|Indiana|Iowa|Kansas|Kentucky|Louisiana|Maine|Maryland|Massachusetts|Michigan|Minnesota|Mississippi|Missouri|Montana|Nebraska|Nevada|New Hampshire|New Jersey|New Mexico|New York|North Carolina|North Dakota|Ohio|Oklahoma|Oregon|Pennsylvania|Rhode Island|South Carolina|South Dakota|Tennessee|Texas|Utah|Vermont|Virginia|Washington|West Virginia|Wisconsin|Wyoming|Puerto Rico';
const ZIP = String.raw`\d{5}(?:-\d{4})?`;
const END = String.raw`(?=\s*(?:,|$))`;

// "12345 Main St" starts with a number that is no ZIP: a ZIP ends its line, or a comma follows.
const zipAt = new RegExp(String.raw`(?:^|[\s,])${ZIP}${END}`, 'm');
// Two letters count in capitals ("Elm Ct" is a street), or right before a ZIP.
const stateAt = [
  new RegExp(String.raw`(?:^|[\s,])(?:${CODES.replaceAll(' ', '|')}|${NAMES})\.?,?\s+${ZIP}${END}`, 'im'),
  new RegExp(String.raw`(?:^|[\s,])(?:${CODES.replaceAll(' ', '|')})\.?${END}`, 'm'),
  new RegExp(String.raw`(?:^|[\s,])(?:${NAMES})${END}`, 'im'),
];
const COUNTRY = /[\s,]+(?:USA|U\.S\.A\.|US|United States(?: of America)?)\.?\s*$/i;
const STREET = /\b(?:street|st|avenue|ave|road|rd|drive|dr|lane|ln|court|ct|boulevard|blvd|highway|hwy|way|place|pl|circle|cir|parkway|pkwy|suite|ste|unit|apt|floor|box)\b\.?/gi;

/** What looks missing from a US postal address: a hint to look again, never a reason to refuse it. Empty address: nothing. */
export function addressGaps(text: string): string[] {
  const address = text.trim().replace(COUNTRY, '');
  if (!address) return [];
  const zip = zipAt.exec(address);
  // The last one: in "New York, NY" the state is the second.
  const states = stateAt.flatMap((r) => [...address.matchAll(new RegExp(r.source, `${r.flags}g`))]);
  const state = states.sort((a, b) => b.index - a.index)[0];
  const before = address.slice(0, state?.index ?? zip?.index ?? address.length);
  return [...(hasCity(before) ? [] : ['city']), ...(state ? [] : ['state']), ...(zip ? [] : ['ZIP code'])];
}

/** The ZIP code of an address, to suggest it elsewhere. Empty when there is none. */
export const zipIn = (text: string): string =>
  [...text.trim().replace(COUNTRY, '').matchAll(new RegExp(zipAt.source, 'gm'))].at(-1)?.[0].replace(/^[\s,]+/, '') ?? '';

/** The last part before the state, without a number: "Mapleton". On one line without commas, what follows the street. */
function hasCity(before: string): boolean {
  const parts = before.split(/[\n,]/).map((p) => p.trim()).filter(Boolean);
  const last = parts.at(-1) ?? '';
  if (!/\d/.test(last)) return parts.length > 1 && /\p{L}{2}/u.test(last);
  const street = [...last.matchAll(STREET)].at(-1);
  return !!street && /\p{L}{2}/u.test(last.slice(street.index + street[0].length).replace(/^\s*\w*\d\w*/, ''));
}

/** "city, state or ZIP code" */
export const listGaps = (gaps: string[]): string => gaps.join(', ').replace(/, ([^,]*)$/, ' or $1');
