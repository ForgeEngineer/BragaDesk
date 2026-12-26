import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { ToastService } from './toast.service';

/** What something was saved to. */
export interface SavedTo {
  company?: { id?: string | null; name?: string | null };
  person?: { id?: string | null; name?: string | null };
  deal?: { id?: string | null; name?: string | null };
}

/** "Saved to Maple Bakery", with "See it" to go there. */
@Injectable({ providedIn: 'root' })
export class SavedService {
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastService);

  show(to: SavedTo, more = ''): void {
    const places = [
      { path: 'companies', ...to.company },
      { path: 'people', ...to.person },
      { path: 'deals', ...to.deal },
    ].filter((p) => p.id && p.name);
    const here = places.find((p) => this.router.url.split(/[?#]/)[0] === `/${p.path}/${p.id}`);
    const place = here ?? places[0];
    const text = [place ? `Saved to ${place.name}.` : 'Saved.', more].filter(Boolean).join(' ');
    // On its own page there is nowhere to go: it is right there.
    this.toasts.show(text, here ? undefined : { label: 'See it', run: () => void this.router.navigateByUrl(place ? `/${place.path}/${place.id}` : '/activity') });
  }
}
