import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { PageTitle } from '../shared/help';

@Component({
  selector: 'bd-not-found',
  imports: [PageTitle, RouterLink],
  template: `<div class="bd-stack"><bd-title help="not-found">This page doesn't exist</bd-title><p><a class="bd-btn bd-btn--main" routerLink="/">Go to Today</a></p></div>`,
})
export class NotFoundPage {}
