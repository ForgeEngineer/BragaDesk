import { Component, inject } from '@angular/core';
import { ToastService } from '../core/toast.service';

export const LOAD_FAILED = 'This part of the app could not be loaded. Check your connection, then load the page again.';

/** In place of a window whose code did not arrive: says so, instead of a button that seems to do nothing. */
@Component({ selector: 'bd-load-failed', template: '' })
export class LoadFailed {
  constructor() {
    inject(ToastService).show(LOAD_FAILED, { label: 'Reload', run: () => location.reload() }, { stay: true });
  }
}
