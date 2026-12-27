import { Injectable, inject } from '@angular/core';
import { AccountService } from './account.service';
import { Api, Query } from './api';
import { ConfirmService } from './confirm.service';
import { openLink } from './links';
import { ToastService } from './toast.service';

/** Whom somebody is about to contact. `answersId`: the message of theirs that is being answered. */
export interface ContactTarget {
  companyId?: string | null;
  personId?: string | null;
  answersId?: string;
}

/** The words of the one question, wherever it is asked. The title says who, how and when. */
export const ANYWAY = { text: 'Contact them anyway?', yes: 'Contact them anyway', danger: false } as const;

/**
 * In a team: "Ana called them yesterday. Contact them anyway?", before anybody is called or written to. With one user there is
 * nothing to ask, and everything happens at once, as if this were not here.
 */
@Injectable({ providedIn: 'root' })
export class ContactGuardService {
  private readonly account = inject(AccountService);
  private readonly api = inject(Api);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  private run = 0;

  /** `go` gets what the user said yes to: it goes along with the message, so the same is not asked again. */
  before(who: ContactTarget, go: (seen?: string) => void): void {
    if (this.account.isTeam()) void this.ask(who, go);
    else go();
  }

  /** For a link that calls somebody or opens their profile: followed after the question. */
  follow(event: Event, who: ContactTarget, then: () => void): void {
    if (!this.account.isTeam()) return then(); // the browser follows it
    event.preventDefault();
    const { href, target } = event.currentTarget as HTMLAnchorElement;
    this.before(who, () => {
      openLink(href, target !== '_blank');
      then();
    });
  }

  private async ask(who: ContactTarget, go: (seen?: string) => void): Promise<void> {
    const mine = ++this.run;
    const query: Query = Object.fromEntries(Object.entries(who).filter(([, id]) => id)) as Query;
    try {
      const { text, seen } = await this.api.checkContact(query);
      if (mine !== this.run) return; // something else was pressed in the meantime
      if (!text || (await this.confirm.ask({ title: text, ...ANYWAY }))) go(seen ?? undefined);
    } catch (error) {
      if (mine === this.run) this.toasts.failed(error);
    }
  }
}
