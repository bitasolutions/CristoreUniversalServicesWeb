import { inject, Injectable } from '@angular/core';
import { AccountNumberSmsResult, Api, AssignNumbersResult, AutomationLogPage, AutomationSettings, AutomationSettingsInput, MonthlyReminderPreview, MonthlyReminderSettings, MonthlyReminderSettingsUpdate, PaymentLinkSettings, PaymentLinkSettingsUpdate, PaymentLinksCreated, PaymentSimulation, PullNowResult, RealRunStatus, ReminderRunNowResult, ScenarioInput, ScenarioQueued, ScenarioRun, SimulatedPaymentInput, SimulatedPaymentStatus, TestPaymentQueued, UndoResult } from '../../api';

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
  /** M26 simulator (Admin only). Previews save and send nothing. */
  previewPayment(input: SimulatedPaymentInput): Promise<PaymentSimulation> { return this.api.request<PaymentSimulation>('/automation/simulate/payment', input); }
  previewScenarios(input: ScenarioInput): Promise<ScenarioRun> { return this.api.request<ScenarioRun>('/automation/simulate/scenarios', input); }
  previewReminders(templateId: number | null): Promise<MonthlyReminderPreview> {
    return this.api.request<MonthlyReminderPreview>('/automation/simulate/reminders' + (templateId ? `?templateId=${templateId}` : ''));
  }
  pullNow(): Promise<PullNowResult> { return this.api.request<PullNowResult>('/automation/pull-now', {}); }
  /** The simulator exists only in Development: elsewhere this call is not found. */
  async simulatorAvailable(): Promise<boolean> {
    try { await this.api.request<{ available: boolean }>('/automation/simulate/available'); return true; } catch { return false; }
  }
  queueScenarios(input: ScenarioInput): Promise<ScenarioQueued> { return this.api.request<ScenarioQueued>('/automation/simulate/real-run/scenarios', input); }
  simulatedStatus(ids: string[]): Promise<SimulatedPaymentStatus[]> {
    return this.api.request<SimulatedPaymentStatus[]>(`/automation/simulate/real-run/status?ids=${encodeURIComponent(ids.join(','))}`);
  }
  undoSimulated(): Promise<UndoResult> { return this.api.request<UndoResult>('/automation/simulate/real-run/undo', {}); }
  realRunStatus(): Promise<RealRunStatus> { return this.api.request<RealRunStatus>('/automation/simulate/real-run'); }
  /** Real test run: saves the payment and really sends the receipt SMS (allow-listed test databases only). */
  queueTestPayment(input: SimulatedPaymentInput): Promise<TestPaymentQueued> { return this.api.request<TestPaymentQueued>('/automation/simulate/real-run/payment', input); }
  runRemindersNow(): Promise<ReminderRunNowResult> { return this.api.request<ReminderRunNowResult>('/automation/simulate/real-run/reminders', {}); }
  log(q: AutomationLogQuery): Promise<AutomationLogPage> {
    const p = new URLSearchParams({ from: q.from, to: q.to, skip: String(q.skip), take: String(q.take) });
    if (q.kind) p.set('kind', q.kind);
    if (q.search.trim()) p.set('search', q.search.trim());
    return this.api.request<AutomationLogPage>(`/automation-log?${p}`);
  }
}
