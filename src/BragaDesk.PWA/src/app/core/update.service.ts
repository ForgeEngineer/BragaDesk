import { Injectable, inject } from '@angular/core';
import { SwUpdate } from '@angular/service-worker';
import { ToastService } from './toast.service';

/** Offers a reload when a new version of the app has been downloaded. Never reloads by itself: someone may be typing. */
@Injectable({ providedIn: 'root' })
export class UpdateService {
  private readonly updates = inject(SwUpdate);
  private readonly toasts = inject(ToastService);

  start(): void {
    if (!this.updates.isEnabled) return;
    this.updates.versionUpdates.subscribe((event) => {
      if (event.type === 'VERSION_READY') {
        this.toasts.show('A new version is ready.', { label: 'Reload', run: () => location.reload() }, { stay: true });
      }
    });
    // The browser only looks when a page is opened; this app stays open for days.
    setInterval(() => void this.updates.checkForUpdate().catch(() => undefined), 60 * 60 * 1000);
  }
}
