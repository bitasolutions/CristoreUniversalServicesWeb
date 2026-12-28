import { inject, Injectable } from '@angular/core';
import { Api } from '../../api';

export interface ReminderSelection { templateId: number; rowIds: number[]; customMessage?: string | null; customerIds?: number[] | null }
export interface ReminderCustomer {
  customerId: number; account: string; name: string; contact: string | null; status: string;
  estateId: number | null; estateName: string | null; houseNo: string | null; road: string | null;
  paymentPeriod: number; smsAllowed: boolean; whatsAppAllowed: boolean; rowId: number | null; balanceRows: number; balance: number | null;
}
export interface ReminderCustomers { year: number; businessDate: string; items: ReminderCustomer[]; roads: string[] }
export interface ReminderRecipient {
  rowId: number | null; account: string; name: string; balance: number | null; mobile: string | null; message: string;
  encoding: string; units: number; limit: number; eligible: boolean; reason: string | null; version: string; customerId: number | null; smsAllowed: boolean; whatsAppAllowed: boolean;
}
export interface ReminderPreview {
  year: number; businessDate: string; templateId: number; templateTitle: string; senderId: string;
  blockedReason: string | null; version: string; items: ReminderRecipient[];
}
export type ReminderState = 'Pending' | 'Skipped' | 'Blocked' | 'Dispatching' | 'Accepted' | 'Rejected' | 'Unknown';
export interface ReminderItem {
  id: number; rowId: number | null; account: string; name: string; balance: number | null; mobile: string | null;
  message: string; state: ReminderState; description: string | null; customerId: number | null;
  /** Provider delivery report (e.g. DeliveredToTerminal) and its time as the provider gives it (EAT); null until known. */
  delivery?: string | null; deliveryTime?: string | null;
}
export interface ReminderBatch {
  id: string; year: number; templateTitle: string; senderId: string; createdUtc: string; expiresUtc: string; items: ReminderItem[];
}
export interface ReminderSummary {
  id: string; year: number; templateTitle: string; createdUtc: string; total: number; pending: number; accepted: number; unconfirmed: number;
}
export interface ReminderHistory { items: ReminderSummary[]; total: number }
@Injectable({ providedIn: 'root' })
export class SmsRemindersService {
  private readonly api = inject(Api);
  customers(estateId: number | null, road: string, period: string, status: string): Promise<ReminderCustomers> {
    const query = new URLSearchParams();
    if (estateId !== null) query.set('estateId', String(estateId));
    if (road) query.set('road', road);
    if (period) query.set('period', period);
    if (status) query.set('status', status);
    return this.api.request('/sms-reminders/customers?' + query);
  }
  preview(input: ReminderSelection): Promise<ReminderPreview> { return this.api.request('/sms-reminders/preview', input); }
  create(id: string, version: string, selection: ReminderSelection): Promise<ReminderBatch> {
    return this.api.request('/sms-reminders/batches', { id, version, selection });
  }
  history(skip = 0): Promise<ReminderHistory> { return this.api.request(`/sms-reminders/batches?skip=${skip}&take=15`); }
  batch(id: string): Promise<ReminderBatch> { return this.api.request(`/sms-reminders/batches/${encodeURIComponent(id)}`); }
  /** The user's last list, or null when they have none. */
  latest(): Promise<ReminderBatch | null> { return this.api.request('/sms-reminders/batches/latest'); }
  stop(id: string): Promise<ReminderBatch> { return this.api.request(`/sms-reminders/batches/${encodeURIComponent(id)}/stop`, {}); }
  next(id: string): Promise<ReminderBatch> { return this.api.request(`/sms-reminders/batches/${encodeURIComponent(id)}/send-next?compact=true`, {}); }
}
