import { Signal, computed, inject, linkedSignal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { ParamReader, UrlParams, change } from './url-filters';

const TYPING_PAUSE_MS = 250;

/** Filters that live in the URL: reading is a signal, changing is a navigation. Lists without a search box have no `q`. */
export function urlFilters<T extends { q?: string; page: number }>(read: (p: ParamReader) => T, write: (f: T) => UrlParams) {
  const route = inject(ActivatedRoute);
  const router = inject(Router);
  const params = toSignal(route.queryParamMap, { requireSync: true });
  const filters: Signal<T> = computed(() => read(params()), { equal: (a, b) => JSON.stringify(a) === JSON.stringify(b) });
  /** What is in the search box; follows the URL (Back), runs ahead of it while typing. */
  const typed = linkedSignal(() => filters().q ?? '');
  let timer: ReturnType<typeof setTimeout> | undefined;

  const go = (changes: Partial<T>, replaceUrl = false): void => {
    clearTimeout(timer);
    void router.navigate([], {
      relativeTo: route,
      queryParams: write(change(filters(), { q: typed().trim(), ...changes })),
      queryParamsHandling: 'merge',
      replaceUrl,
    });
  };
  const type = (text: string): void => {
    typed.set(text);
    clearTimeout(timer);
    // The first letters make one history entry; the rest of the word replaces it, so Back skips the typing.
    timer = setTimeout(() => {
      if (text.trim() !== filters().q) go({}, filters().q !== '');
    }, TYPING_PAUSE_MS);
  };
  return { filters, typed, go, type };
}
