import { inject, Injectable } from '@angular/core';
import { AccountNumberSmsResult, Api, AssignNumbersResult, AutomationLogPage, AutomationSettings, AutomationSettingsInput, MonthlyReminderSettings, MonthlyReminderSettingsUpdate, PaymentLinkSettings, PaymentLinkSettingsUpdate, PaymentLinksCreated } from '../../api';

export interface AutomationLogQuery { from: string; to: string; kind: string; search: string; skip: number; take: number }

/** M21 automation API: company letter, Require ID number, numbering customers, account-number SMS and the automation log. */
@Injectable({ providedIn: 'root' })
export class AutomationService {
  private readonly api = inject(Api);
  settings(): Promise<AutomationSettings> { return this.api.request<AutomationSettings>('/settings/automation'); }
  save(version: string, changes: AutomationSettingsInput): Promise<AutomationSettings> {
    return this.api.request<AutomationSettings>('/settings/automation', { version, changes }, 'PUT');
  }
  /** M22 payment links. */
  paymentLinks(): Promise<PaymentLinkSettings> { return this.api.request<PaymentLinkSettings>('/settings/payment-links'); }
  savePaymentLinks(update: PaymentLinkSettingsUpdate): Promise<PaymentLinkSettings> {
    return this.api.request<PaymentLinkSettings>('/settings/payment-links', update, 'PUT');
  }
  /** M25 monthly balance reminders. */
  monthlyReminders(): Promise<MonthlyReminderSettings> { return this.api.request<MonthlyReminderSettings>('/settings/monthly-reminders'); }
  saveMonthlyReminders(update: MonthlyReminderSettingsUpdate): Promise<MonthlyReminderSettings> {
    return this.api.request<MonthlyReminderSettings>('/settings/monthly-reminders', update, 'PUT');
  }
  newPaymentLinks(): Promise<PaymentLinksCreated> { return this.api.request<PaymentLinksCreated>('/settings/payment-links/new', {}); }
  assignNumbers(): Promise<AssignNumbersResult> { return this.api.request<AssignNumbersResult>('/settings/automation/assign-numbers', {}); }
  /** A real SMS (messages.send; 5 a minute). */
  sendAccountNumber(customerId: number): Promise<AccountNumberSmsResult> {
    return this.api.request<AccountNumberSmsResult>(`/customers/${customerId}/send-account-number`, {});
  }
  log(q: AutomationLogQuery): Promise<AutomationLogPage> {
    const p = new URLSearchParams({ from: q.from, to: q.to, skip: String(q.skip), take: String(q.take) });
    if (q.kind) p.set('kind', q.kind);
    if (q.search.trim()) p.set('search', q.search.trim());
    return this.api.request<AutomationLogPage>(`/automation-log?${p}`);
  }
}
