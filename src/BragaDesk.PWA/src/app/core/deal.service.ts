import { Injectable, inject } from '@angular/core';
import { Api, RecordKind } from './api';
import { ConfirmService } from './confirm.service';
import { CUSTOMER, DEAL_STAGES, Deal, LEAD, Stage, labelOf } from './models';
import { ToastService } from './toast.service';

/** Who a deal is with, when they are still a lead. */
export interface DealLead {
  kind: RecordKind;
  id: string;
  name: string;
}

/** Moving a deal along, wherever it is done from. */
@Injectable({ providedIn: 'root' })
export class DealService {
  private readonly api = inject(Api);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);

  /** To any stage but Lost, which asks for a reason first. Throws when the server refuses. */
  async moveTo(deal: Deal, stage: number): Promise<void> {
    if (stage === Stage.Won) return this.win(deal);
    await (deal.isOpen ? this.api.moveDeal(deal.id, stage) : this.api.reopenDeal(deal.id, stage));
    this.toasts.show(`Moved to ${labelOf(DEAL_STAGES, stage)}.`);
  }

  async win(deal: Deal): Promise<void> {
    await this.api.winDeal(deal.id);
    this.toasts.show('Marked as won.');
    void this.offerCustomer(deal);
  }

  /** The company the deal is with, or the person when there is no company; only while they are a lead. */
  async leadOf(deal: Deal): Promise<DealLead | null> {
    const person = !deal.companyId && deal.personId ? await this.api.person(deal.personId) : null;
    const companyId = deal.companyId ?? person?.companyId;
    if (companyId) {
      const { company } = await this.api.company(companyId);
      return company.status === LEAD ? { kind: 'companies', id: company.id, name: company.name } : null;
    }
    return person?.status === LEAD ? { kind: 'people', id: person.id, name: person.name } : null;
  }

  async markCustomer(lead: DealLead): Promise<void> {
    try {
      await this.api.setStatus(lead.kind, lead.id, CUSTOMER);
      this.toasts.show(`${lead.name} is now a customer.`);
    } catch (error) {
      this.toasts.failed(error);
    }
  }

  /** Only asks. The deal is won either way, and its page keeps offering this. */
  private async offerCustomer(deal: Deal): Promise<void> {
    const lead = await this.leadOf(deal).catch(() => null);
    if (!lead) return;
    const yes = await this.confirm.ask({
      title: `Mark ${lead.name} as a customer?`,
      text: 'You won this deal, and they are still listed as a lead.',
      yes: 'Mark as customer',
      no: 'Not now',
      danger: false,
    });
    if (yes) await this.markCustomer(lead);
  }
}
