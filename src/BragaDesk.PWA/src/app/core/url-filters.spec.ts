import {
  ActivityFilters, CompanyFilters, UrlParams, activityApiQuery, activityUrlParams, change, companyApiQuery, companyApiSort, companySort, companyUrlParams,
  dealUrlParams, peopleApiQuery, peopleUrlParams, readActivityFilters, readCompanyFilters, readDealFilters, readPeopleFilters, safeReturnUrl,
} from './url-filters';

const from = (query: string) => new URLSearchParams(query);
const toQuery = (params: UrlParams) =>
  new URLSearchParams(Object.entries(params).flatMap(([name, value]) => [value ?? []].flat().map((v) => [name, v]))).toString();
const NONE: CompanyFilters = { q: '', view: null, tags: [], reachable: false, imported: null, sort: null, page: 1 };

describe('list filters in the URL', () => {
  it('an empty URL is no filter, and no filter is an empty URL', () => {
    expect(readCompanyFilters(from(''))).toEqual(NONE);
    expect(toQuery(companyUrlParams(NONE))).toBe('');
    expect(toQuery(peopleUrlParams(readPeopleFilters(from(''))))).toBe('');
  });

  it('survive the round trip, odd characters included', () => {
    const filters: CompanyFilters = { q: 'a&b = "ç" 100%', view: 'waitingOnReply', tags: ['juniper county', 'east side'], reachable: true, imported: null, sort: 'updated', page: 3 };
    expect(readCompanyFilters(from(toQuery(companyUrlParams(filters))))).toEqual(filters);
    const people = { q: 'o\'neil', status: 2, tags: ['vip+', 'a&b'], page: 2 };
    expect(readPeopleFilters(from(toQuery(peopleUrlParams(people))))).toEqual(people);
  });

  it('nonsense in a link means no filter, never an error', () => {
    expect(readCompanyFilters(from('view=hack&reachable=1&sort=x&page=-2&tag=%20&tag=&q=%20'))).toEqual(NONE);
    for (const page of ['0', '1.5', 'x', '99999999999', '']) expect(readCompanyFilters(from(`page=${page}`)).page).toBe(1);
    expect(readPeopleFilters(from('status=9')).status).toBeNull();
  });

  it('changing a filter goes back to page 1; turning the page keeps the filters', () => {
    const filters = { ...NONE, q: 'roof', page: 4 };
    expect(change(filters, { reachable: true })).toEqual({ ...NONE, q: 'roof', reachable: true, page: 1 });
    expect(change(filters, { page: 5 })).toEqual({ ...filters, page: 5 });
  });

  it('asks the API under its own names, without the view or page', () => {
    expect(companyApiQuery({ q: 'roof', view: 'customers', tags: ['x', 'y'], reachable: true, imported: null, sort: 'name', page: 2 })).toEqual({ search: 'roof', tag: ['x', 'y'], reachable: 'true' });
    expect(companyApiQuery(NONE)).toEqual({});
  });

  it('the same tag twice is one tag', () => {
    expect(readCompanyFilters(from('tag=a&tag=b&tag=a')).tags).toEqual(['a', 'b']);
  });

  it('never contacted starts with the best to contact; a chosen order wins', () => {
    expect(companySort({ view: 'neverContacted', sort: null })).toBe('best');
    expect(companySort({ view: 'customers', sort: null })).toBe('name');
    expect(companySort({ view: 'neverContacted', sort: 'name' })).toBe('name');
  });

  it('activity: hides import notes unless asked, and ignores days that do not exist', () => {
    const none: ActivityFilters = { type: null, direction: null, from: null, to: null, imported: false, page: 1 };
    expect(readActivityFilters(from('type=9&direction=x&from=2026-02-30&to=tomorrow'))).toEqual(none);
    expect(activityApiQuery(none)).toEqual({ imported: 'false' });
    expect(readActivityFilters(from('from=2026-12-20&to=2026-12-10'))).toEqual({ ...none, from: '2026-12-10', to: '2026-12-20' });
    const all: ActivityFilters = { type: 1, direction: 2, from: '2026-12-01', to: '2026-12-31', imported: true, page: 2 };
    expect(readActivityFilters(from(toQuery(activityUrlParams(all))))).toEqual(all);
    expect(activityApiQuery(all)).toEqual({ type: '1', direction: '2', fromDate: '2026-12-01', toDate: '2026-12-31' });
  });

  it('deals: the board at its first stage is an empty URL; Lost is not a stage of the board', () => {
    expect(toQuery(dealUrlParams(readDealFilters(from(''))))).toBe('');
    expect(readDealFilters(from('show=lost&page=2'))).toEqual({ lost: true, stage: 1, page: 2 });
    expect(readDealFilters(from('stage=6')).stage).toBe(1);
  });

  it('whose they are: mine, nobody\'s or one user\'s; anything else is no filter', () => {
    const ana = '0193f0aa-1111-7222-8333-444455556666';
    for (const inCharge of ['me', 'nobody', ana]) {
      const f = readCompanyFilters(from(`inCharge=${inCharge}`));
      expect(f).toEqual({ ...NONE, inCharge });
      expect(toQuery(companyUrlParams(f))).toBe(`inCharge=${inCharge}`);
      expect(companyApiQuery(f)).toEqual({ inCharge });
      expect(readPeopleFilters(from(toQuery(peopleUrlParams({ q: '', status: null, tags: [], page: 1, inCharge })))).inCharge).toBe(inCharge);
      expect(toQuery(dealUrlParams(readDealFilters(from(`inCharge=${inCharge}`))))).toBe(`inCharge=${inCharge}`);
    }
    expect(readCompanyFilters(from('inCharge=ana'))).toEqual(NONE);
    expect(activityApiQuery(readActivityFilters(from(`by=${ana}`)))).toEqual({ imported: 'false', by: ana });
    expect(readActivityFilters(from('by=me')).by).toBeUndefined();
  });

  it('after signing in only goes to pages of this app', () => {
    expect(safeReturnUrl('/companies?tag=x')).toBe('/companies?tag=x');
    for (const bad of [null, '', 'https://evil.example', '//evil.example', '/\\evil.example', 'javascript:alert(1)', '/sign-in', '/register']) {
      expect(safeReturnUrl(bad)).toBe('/');
    }
  });

  it('keeps "Nearest first" and "without a distance" in the URL, for both lists', () => {
    const read = (params: Record<string, string>) => ({ get: (n: string) => params[n] ?? null, getAll: () => [] });
    const companies = readCompanyFilters(read({ sort: 'nearest', place: 'missing' }));
    expect([companies.sort, companies.withoutPlace]).toEqual(['nearest', true]);
    expect(companyApiSort(companies)).toEqual({ sortBy: 'nearest' });
    expect(companyApiQuery(companies)).toEqual({ withoutPlace: 'true' });
    expect(companyUrlParams(companies)).toMatchObject({ sort: 'nearest', place: 'missing' });

    const people = readPeopleFilters(read({ sort: 'nearest', place: 'missing' }));
    expect(peopleUrlParams(people)).toMatchObject({ sort: 'nearest', place: 'missing' });
    expect(peopleApiQuery(people)).toEqual({ withoutPlace: 'true' });
    expect(readPeopleFilters(read({ sort: 'far', place: 'x' }))).toMatchObject({ sort: undefined, withoutPlace: undefined });
  });
});
