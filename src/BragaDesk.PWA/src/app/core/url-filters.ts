/**
 * The filters of every list live in the page's URL, so Back works and a link reopens the same view. These pure
 * functions are the only place that knows the parameter names; anything unknown falls back to "no filter".
 */

export const COMPANY_VIEWS = ['neverContacted', 'waitingOnReply', 'activeDeal', 'customers'] as const;
export type CompanyView = (typeof COMPANY_VIEWS)[number];

export const COMPANY_SORTS = ['best', 'nearest', 'name', 'updated'] as const;
export type CompanySort = (typeof COMPANY_SORTS)[number];

export const PEOPLE_SORTS = ['name', 'nearest'] as const;
export type PeopleSort = (typeof PEOPLE_SORTS)[number];

export interface CompanyFilters {
  q: string;
  view: CompanyView | null;
  /** The company has all of them. */
  tags: string[];
  reachable: boolean;
  /** The companies one import added: the moments it began and ended saving. */
  imported: { from: string; to: string } | null;
  /** null: the view's own order (see companySort). */
  sort: CompanySort | null;
  /** Only those whose distance isn't known. */
  withoutPlace?: boolean;
  page: number;
  inCharge?: InChargeFilter;
}
/** Whose they are: 'me', 'nobody', or a user's id. Missing: everybody's. */
export type InChargeFilter = string | undefined;

export interface PeopleFilters {
  q: string;
  status: number | null;
  tags: string[];
  /** Missing: by name. */
  sort?: PeopleSort;
  withoutPlace?: boolean;
  page: number;
  inCharge?: InChargeFilter;
}

export interface ActivityFilters {
  type: number | null;
  direction: number | null;
  /** Days of the account's calendar, both included. */
  from: string | null;
  to: string | null;
  /** Also the notes the spreadsheet import wrote. */
  imported: boolean;
  page: number;
  /** Only what this user did. */
  by?: string;
}

export interface DealFilters {
  lost: boolean;
  /** The stage a phone shows. */
  stage: number;
  page: number;
  inCharge?: InChargeFilter;
}

export interface ParamReader {
  get(name: string): string | null;
  getAll(name: string): string[];
}

/** null removes the parameter from the URL. */
export type UrlParams = Record<string, string | string[] | null>;

const text = (p: ParamReader, name: string): string => p.get(name)?.trim() ?? '';

function wholeNumber(p: ParamReader, name: string, max = 9_999_999): number | null {
  const value = p.get(name);
  return value !== null && /^[1-9]\d{0,6}$/.test(value) && Number(value) <= max ? Number(value) : null;
}

/** A real day, not one still being typed ("0002-01-05"). */
export function validDay(value: string | null): string | null {
  if (!value || value < '1900') return null;
  const time = /^\d{4}-\d{2}-\d{2}$/.test(value) ? Date.parse(`${value}T00:00:00Z`) : NaN;
  return !Number.isNaN(time) && new Date(time).toISOString().startsWith(value) ? value : null;
}

const tags = (p: ParamReader): string[] => [...new Set(p.getAll('tag').map((t) => t.trim()).filter(Boolean))];
const userId = (value: string | null): string | undefined => (value && /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(value) ? value : undefined);
const inChargeOf = (p: ParamReader): InChargeFilter => {
  const value = p.get('inCharge');
  return value === 'me' || value === 'nobody' ? value : userId(value);
};
const withoutPlace = (p: ParamReader): true | undefined => p.get('place') === 'missing' || undefined;
const pageOf = (p: ParamReader): number => wholeNumber(p, 'page') ?? 1;
const pageParam = (page: number): string | null => (page > 1 ? String(page) : null);

/** Moments as the API writes them. They are passed on as they are: a Date would lose the last digits. */
function importOf(p: ParamReader): CompanyFilters['imported'] {
  const [from, to] = [p.get('importedFrom') ?? '', p.get('importedTo') ?? ''];
  return [from, to].every((t) => /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{1,7})?Z$/.test(t) && !Number.isNaN(Date.parse(t))) ? { from, to } : null;
}

export function readCompanyFilters(p: ParamReader): CompanyFilters {
  const view = p.get('view');
  const sort = p.get('sort');
  return {
    q: text(p, 'q'),
    view: COMPANY_VIEWS.find((v) => v === view) ?? null,
    tags: tags(p),
    reachable: p.get('reachable') === 'true',
    imported: importOf(p),
    sort: COMPANY_SORTS.find((s) => s === sort) ?? null,
    withoutPlace: withoutPlace(p),
    page: pageOf(p),
    inCharge: inChargeOf(p),
  };
}

export function companyUrlParams(f: CompanyFilters): UrlParams {
  return {
    q: f.q || null,
    view: f.view,
    tag: f.tags.length ? f.tags : null,
    reachable: f.reachable ? 'true' : null,
    importedFrom: f.imported?.from ?? null,
    importedTo: f.imported?.to ?? null,
    sort: f.sort,
    place: f.withoutPlace ? 'missing' : null,
    page: pageParam(f.page),
    inCharge: f.inCharge ?? null,
  };
}

/** The order the list is in. "Never contacted" is a list to work through, so the best ones to contact come first. */
export const companySort = (f: Pick<CompanyFilters, 'view' | 'sort'>): CompanySort => f.sort ?? (f.view === 'neverContacted' ? 'best' : 'name');

export function readPeopleFilters(p: ParamReader): PeopleFilters {
  return { q: text(p, 'q'), status: wholeNumber(p, 'status', 4), tags: tags(p), sort: PEOPLE_SORTS.find((s) => s === p.get('sort')), withoutPlace: withoutPlace(p), page: pageOf(p), inCharge: inChargeOf(p) };
}

export function peopleUrlParams(f: PeopleFilters): UrlParams {
  return {
    q: f.q || null,
    status: f.status === null ? null : String(f.status),
    tag: f.tags.length ? f.tags : null,
    sort: f.sort ?? null,
    place: f.withoutPlace ? 'missing' : null,
    page: pageParam(f.page),
    inCharge: f.inCharge ?? null,
  };
}

export function readActivityFilters(p: ParamReader): ActivityFilters {
  const days = [validDay(p.get('from')), validDay(p.get('to'))];
  if (days[0] && days[1] && days[0] > days[1]) days.reverse(); // the two days around it, whichever was chosen first
  return {
    type: wholeNumber(p, 'type', 5),
    direction: wholeNumber(p, 'direction', 2), // notes have no direction
    from: days[0],
    to: days[1],
    imported: p.get('imported') === 'true',
    page: pageOf(p),
    by: userId(p.get('by')),
  };
}

export function activityUrlParams(f: ActivityFilters): UrlParams {
  return {
    type: f.type === null ? null : String(f.type),
    direction: f.direction === null ? null : String(f.direction),
    from: f.from,
    to: f.to,
    imported: f.imported ? 'true' : null,
    page: pageParam(f.page),
    by: f.by ?? null,
  };
}

export function readDealFilters(p: ParamReader): DealFilters {
  return { lost: p.get('show') === 'lost', stage: wholeNumber(p, 'stage', 5) ?? 1, page: pageOf(p), inCharge: inChargeOf(p) };
}

export function dealUrlParams(f: DealFilters): UrlParams {
  return { show: f.lost ? 'lost' : null, stage: f.stage > 1 ? String(f.stage) : null, page: pageParam(f.page), inCharge: f.inCharge ?? null };
}

/** Changing any filter starts again at page 1; only a page change keeps the page. */
export function change<T extends { page: number }>(filters: T, changes: Partial<T>): T {
  return { ...filters, page: 1, ...changes };
}

type ApiQuery = Record<string, string | string[]>;

export const inChargeApiQuery = (f: { inCharge?: InChargeFilter }): ApiQuery => (f.inCharge ? { inCharge: f.inCharge } : {});
/** What the API is asked (its own parameter names), without view, sort and page: the view counts and the list share it. */
export function companyApiQuery(f: CompanyFilters): ApiQuery {
  return {
    ...(f.q ? { search: f.q } : {}),
    ...(f.tags.length ? { tag: f.tags } : {}),
    ...(f.reachable ? { reachable: 'true' } : {}),
    ...(f.imported ? { importedFrom: f.imported.from, importedTo: f.imported.to } : {}),
    ...(f.withoutPlace ? { withoutPlace: 'true' } : {}),
    ...inChargeApiQuery(f),
  };
}

const API_SORT: Record<CompanySort, ApiQuery> = {
  best: { sortBy: 'bestContact' },
  nearest: { sortBy: 'nearest' },
  name: { sortBy: 'name' },
  updated: { sortBy: 'updatedUtc', sortDescending: 'true' },
};
export const companyApiSort = (f: CompanyFilters): ApiQuery => API_SORT[companySort(f)];

export function peopleApiQuery(f: PeopleFilters): ApiQuery {
  return {
    ...(f.q ? { search: f.q } : {}),
    ...(f.status ? { status: String(f.status) } : {}),
    ...(f.tags.length ? { tag: f.tags } : {}),
    ...(f.withoutPlace ? { withoutPlace: 'true' } : {}),
    ...inChargeApiQuery(f),
  };
}

export function activityApiQuery(f: ActivityFilters): ApiQuery {
  return {
    ...(f.type ? { type: String(f.type) } : {}),
    ...(f.direction ? { direction: String(f.direction) } : {}),
    ...(f.from ? { fromDate: f.from } : {}),
    ...(f.to ? { toDate: f.to } : {}),
    ...(f.imported ? {} : { imported: 'false' }),
    ...(f.by ? { by: f.by } : {}),
  };
}

/** Where to go after signing in: a path inside this app, or Today. */
export function safeReturnUrl(url: string | null): string {
  return url && /^\/(?![/\\])/.test(url) && !url.startsWith('/sign-in') && !/^\/(register|join|reset)\b/.test(url) ? url : '/';
}
