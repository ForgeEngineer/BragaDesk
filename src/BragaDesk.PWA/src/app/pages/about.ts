import { Component } from '@angular/core';
import { APP_NAME, APP_VERSION, AUTHOR, AUTHOR_TITLE, GITHUB_URL, LICENSE_NAME, LICENSE_URL, REQUIRED_NOTICE, WEBSITE_URL } from '../app-info';
import { PageTitle } from '../shared/help';

/** /about. The license asks everybody who shares a copy to keep the notice. */
@Component({
  selector: 'bd-about',
  imports: [PageTitle],
  template: `
    <div class="bd-stack page">
      <bd-title help="about">About</bd-title>
      <div class="bd-card">
        <p class="name"><img src="icons/icon.svg" alt="" width="44" height="44" /> <strong>{{ app }}</strong></p>
        <p>{{ app }}. Created by {{ author }}, {{ title }}.</p>
        <p class="bd-actions">
          <a class="bd-btn" [href]="github" target="_blank" rel="noopener noreferrer">GitHub</a>
          <a class="bd-btn" [href]="website" target="_blank" rel="noopener noreferrer">{{ websiteName }}</a>
        </p>
        <p>Version {{ version }}</p>
        <p>You can use, change and share it for free, but you can't use it to make a product that competes with it.
          <a [href]="licenseUrl" target="_blank" rel="noopener noreferrer">Read the license ({{ license }})</a></p>
        <p>It comes as it is, without warranty. You use it at your own risk.</p>
        <p class="bd-small bd-muted bd-break">{{ notice }}</p>
      </div>
    </div>
  `,
  styles: `.page { max-width: 760px; } .bd-card { display: grid; gap: var(--space-4); padding: var(--space-5); } .name { display: flex; align-items: center; gap: var(--space-3); font-size: 22px; }`,
})
export class AboutPage {
  protected readonly app = APP_NAME;
  protected readonly version = APP_VERSION;
  protected readonly author = AUTHOR;
  protected readonly title = AUTHOR_TITLE;
  protected readonly github = GITHUB_URL;
  protected readonly website = WEBSITE_URL;
  protected readonly websiteName = new URL(WEBSITE_URL).host;
  protected readonly license = LICENSE_NAME;
  protected readonly licenseUrl = LICENSE_URL;
  protected readonly notice = REQUIRED_NOTICE;
}
