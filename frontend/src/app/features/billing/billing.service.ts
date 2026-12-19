import { inject, Injectable } from '@angular/core';
import { Api, Estate } from '../../api';

/** M13 regular-customer billing: preview and generate a year, run log, payments with what they updated, reversal. The server validates and audits. */
export const BILLING_FLAGS = ['Credit carried', 'Paid nothing', 'New customer', 'Missing bills'] as const;
export type BillingFlag = typeof BILLING_FLAGS[number];
export interface BillingPreviewLine {
  account: string; name: string; estateName: string | null; houseNo: string; charges: number; startingMonth: number;
  previousBf: number | null; previousReceived: number | null; newBf: number; billLines: number; flags: BillingFlag[];
}
export interface BillingPreview {
  year: number; items: BillingPreviewLine[]; total: number; customers: number; billLines: number; totalBf: number; flagCounts: Record<string, number>;
}
export interface BillingRun { id: number; year: number; username: string; recordedUtc: string; customers: number; rowsCreated: number; billLines: number; totalBf: number }
export interface BillingRunList { items: BillingRun[]; total: number }
export interface BillingRunLine {
  account: string; name: string; balanceId: number; rowCreated: boolean; billLines: number; startingMonth: number;
  previousCharges: number | null; previousBf: number | null; previousReceived: number | null; newBf: number; flags: string;
}
export interface BillingRunPage { run: BillingRun; items: BillingRunLine[]; total: number }
export interface RegularCustomer {
  account: string; name: string; contact: string | null; estateName: string | null; houseNo: string; status: string; charges: number; year: number | null; balance: number | null;
}
export interface RegularPaymentInput { account: string; date: string; amount: number; mode: string; accountId: number | null; reference: string | null; notes: string | null }
export interface PaymentEffect { reversal: boolean; table: string; rowId: number; column: string; before: number | null; after: number | null }
export interface RegularPayment {
  id: number; number: string; account: string; name: string; date: string; year: number; amount: number; mode: string; accountName: string;
  reference: string | null; notes: string | null; username: string; recordedUtc: string; reversed: boolean; reverseReason: string | null; reversedBy: string | null;
  effects: PaymentEffect[];
}
export interface RegularPaymentPage { items: RegularPayment[]; total: number; totalAmount: number }
export interface RegularPaymentFilter { search: string; from: string; to: string }

export const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
/** In December the next year is prepared; otherwise the current one (same rule as the server). */
export function defaultBillingYear(d = new Date()): number { return d.getMonth() === 11 ? d.getFullYear() + 1 : d.getFullYear(); }
/** Plain words for the stored table/column names of a payment effect. */
export function effectLabel(e: PaymentEffect): string {
  const table: Record<string, string> = { paidtoday: 'Payments today (paidtoday)', customer_statement: 'Customer statement', balance: 'Yearly balance', money_movement: 'Money account' };
  const column: Record<string, string> = { bf: 'Brought forward', openingbalance: 'Opening balance', cbalance: 'Current balance', '(new row)': 'New entry' };
  return `${table[e.table] ?? e.table} · ${column[e.column] ?? e.column.charAt(0).toUpperCase() + e.column.slice(1)}`;
}

@Injectable({ providedIn: 'root' })
export class BillingService {
  private readonly api = inject(Api);

  estateOptions(): Promise<Estate[]> { return this.api.request<Estate[]>('/billing/estate-options'); }
  preview(year: number, estateId: number | null, flag: string, skip: number, take: number): Promise<BillingPreview> {
    const q = new URLSearchParams({ year: String(year), skip: String(skip), take: String(take) });
    if (estateId !== null) q.set('estateId', String(estateId));
    if (flag) q.set('flag', flag);
    return this.api.request<BillingPreview>(`/billing/preview?${q}`);
  }
  generate(year: number): Promise<BillingRun> { return this.api.request<BillingRun>('/billing/runs', { year }); }
  runs(skip: number, take: number): Promise<BillingRunList> { return this.api.request<BillingRunList>(`/billing/runs?skip=${skip}&take=${take}`); }
  run(id: number, search: string, skip: number, take: number): Promise<BillingRunPage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (search.trim()) q.set('search', search.trim());
    return this.api.request<BillingRunPage>(`/billing/runs/${id}?${q}`);
  }
  customers(search: string): Promise<RegularCustomer[]> {
    const q = new URLSearchParams(); if (search.trim()) q.set('search', search.trim());
    return this.api.request<RegularCustomer[]>(`/billing/customers?${q}`);
  }
  payments(f: RegularPaymentFilter, skip: number, take: number): Promise<RegularPaymentPage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.from) q.set('from', f.from);
    if (f.to) q.set('to', f.to);
    return this.api.request<RegularPaymentPage>(`/billing/payments?${q}`);
  }
  payment(id: number): Promise<RegularPayment> { return this.api.request<RegularPayment>(`/billing/payments/${id}`); }
  receive(input: RegularPaymentInput): Promise<RegularPayment> { return this.api.request<RegularPayment>('/billing/payments', input); }
  reverse(id: number, reason: string): Promise<RegularPayment> { return this.api.request<RegularPayment>(`/billing/payments/${id}/reverse`, { reason }); }
}
