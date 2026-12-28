import { inject, Injectable } from '@angular/core';
import { Api, Estate } from '../../api';
import { PdfHeader } from '../../shared/pdf/pdf-renderer.service';

/** M13 regular-customer billing: preview and generate a year, run log, payments with what they updated, reversal. The server validates and audits. */
export const BILLING_FLAGS = ['Credit carried', 'Paid nothing', 'No payment 12 months', 'Missing bills'] as const;
/** M32: owing and nothing paid in the 12 months up to today; the Generate box can leave them out and set them InActive. */
export const NO_RECENT_PAYMENT = 'No payment 12 months';
export type BillingFlag = typeof BILLING_FLAGS[number];
export interface BillingPreviewLine {
  account: string; name: string; estateName: string | null; houseNo: string; charges: number; startingMonth: number;
  previousBf: number | null; previousReceived: number | null; newBf: number; billLines: number; flags: BillingFlag[];
}
export interface BillingPreview {
  year: number; items: BillingPreviewLine[]; total: number; customers: number; billLines: number; totalBf: number; flagCounts: Record<string, number>;
  /** With the exclude box ticked: how many would be set InActive (left out of the totals). */
  toInactivate: number;
}
export interface BillingRun { id: number; year: number; username: string; recordedUtc: string; customers: number; rowsCreated: number; billLines: number; totalBf: number; inactivated: number }
export interface BillingRunInactiveLine { customerId: number | null; account: string; name: string; newBf: number; status: string; reactivatedUtc: string | null; reactivatedBy: string | null }
export interface BillingRunInactivePage { items: BillingRunInactiveLine[]; total: number }
export interface CustomerReactivation { customerId: number; account: string; yearsAdded: number[] }
export interface BillingRunList { items: BillingRun[]; total: number }
export interface BillingRunLine {
  account: string; name: string; balanceId: number; rowCreated: boolean; billLines: number; startingMonth: number;
  previousCharges: number | null; previousBf: number | null; previousReceived: number | null; newBf: number; flags: string;
}
export interface BillingRunPage { run: BillingRun; items: BillingRunLine[]; total: number }
export interface RegularCustomer {
  account: string; name: string; contact: string | null; estateName: string | null; houseNo: string; status: string; charges: number; year: number | null; balance: number | null;
}
/** year/date: current EAT business year only. The whole amount goes to the chosen open month, never split. */
export interface RegularPaymentInput {
  account: string; date: string; amount: number; mode: string; accountId: number | null; reference: string | null; notes: string | null; year: number; month: number;
}
/** Current EAT year only: open lists billed months (1-12) with nothing paid yet. months[0] is January. */
export interface RegularOpenMonths { year: number; startingMonth: number; charges: number; months: number[]; open: number[] }
export interface PaymentEffect { reversal: boolean; table: string; rowId: number; column: string; before: number | null; after: number | null }
export interface RegularPayment {
  id: number; number: string; account: string; name: string; date: string; year: number; month: number; amount: number; mode: string; accountName: string;
  reference: string | null; notes: string | null; username: string; recordedUtc: string; reversed: boolean; reverseReason: string | null; reversedBy: string | null;
  effects: PaymentEffect[];
  /** After matching an M-Pesa payment by hand: where its receipt is going, or why it is not sent. Absent when receipts are off. */
  receipt?: ReceiptNotice | null;
}
export interface ReceiptNotice { sending: boolean; phone: string | null; reason: string | null }

/** One customer's year month by month (desktop GeneralList). months[0] is January. gaps: due months with nothing paid. */
export interface BillingMonthlyRow {
  rowId: number; account: string; name: string; contact: string | null; houseNo: string | null; estateName: string | null; charges: number; bf: number;
  startingMonth: number; months: number[]; paid: number; balance: number; gaps: number; short: number; states: MonthState[]; paymentPeriod: number;
}
/**
 * How a month reads, judged by the running balance (desktop SendSms rule: months due x charges + B/F - paid):
 * none: before the first billed month; skipped: due, nothing paid and the balance owes; short: paid less than the charge while owing;
 * covered: nothing paid but earlier payments cover it; paid; future: not due yet and not covered.
 */
export type MonthState = 'none' | 'skipped' | 'short' | 'covered' | 'paid' | 'future';
export interface BillingMonthlyQuery {
  year: number; estateId: number | null; search: string; gapsOnly: boolean; balance: '' | 'owing' | 'clear'; period: number | null;
}
export interface RegularMonthEditInput {
  expected: number; amount: number; date: string; mode: string; accountId: number | null; reference: string | null; reason: string;
}
export interface RegularMonthEdit {
  id: number; number: string; account: string; name: string; year: number; month: number; before: number; after: number; date: string;
  mode: string; accountName: string; reference: string | null; reason: string; username: string; recordedUtc: string; effects: PaymentEffect[];
}
/** kind Payment: a received payment; kind Edit: a month set directly (amount = after - before). */
export interface PaymentEntry {
  kind: 'Payment' | 'Edit'; id: number; number: string; date: string; recordedUtc: string; account: string; name: string; year: number; month: number;
  amount: number; before: number | null; after: number | null; mode: string; accountName: string; reference: string | null; note: string | null;
  username: string; reversed: boolean;
}
export interface ModeTotal { mode: string; count: number; amount: number }
/** totalAmount and byMode leave reversed payments out. */
export interface PaymentEntryPage { items: PaymentEntry[]; total: number; totalAmount: number; byMode: ModeTotal[] }
/** account: one customer's entries only (exact account number). */
export interface PaymentEntryFilter { search: string; from: string; to: string; mode: string; kind: '' | 'Payment' | 'Edit'; account?: string }
/** upToMonth: 12 for a closed year, this month for the current year, 0 for a future year. */
export interface BillingMonthlyPage { year: number; upToMonth: number; items: BillingMonthlyRow[]; total: number; monthTotals: number[]; customersWithGaps: number }
export const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
export const PAYMENT_PERIODS: { value: number; label: string }[] = [{ value: 1, label: 'Monthly' }, { value: 3, label: 'Quarterly' }, { value: 6, label: 'Half yearly' }, { value: 12, label: 'Yearly' }];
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
  preview(year: number, estateId: number | null, flag: string, skip: number, take: number, excludeUnpaid = false): Promise<BillingPreview> {
    const q = new URLSearchParams({ year: String(year), skip: String(skip), take: String(take) });
    if (excludeUnpaid) q.set('excludeUnpaid', 'true');
    if (estateId !== null) q.set('estateId', String(estateId));
    if (flag) q.set('flag', flag);
    return this.api.request<BillingPreview>(`/billing/preview?${q}`);
  }
/** all: every matching row (printing and Excel); skip and take are then ignored. */
  monthly(f: BillingMonthlyQuery, skip: number, take: number, all = false): Promise<BillingMonthlyPage> {
    const q = new URLSearchParams({ year: String(f.year), skip: String(skip), take: String(take) });
    if (f.estateId !== null) q.set('estateId', String(f.estateId));
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.gapsOnly) q.set('gapsOnly', 'true');
    if (f.balance) q.set('balance', f.balance);
    if (f.period !== null) q.set('period', String(f.period));
    if (all) q.set('all', 'true');
    return this.api.request<BillingMonthlyPage>(`/billing/monthly?${q}`);
  }
  editMonth(rowId: number, month: number, input: RegularMonthEditInput): Promise<RegularMonthEdit> {
    return this.api.request<RegularMonthEdit>(`/billing/monthly/${rowId}/months/${month}`, input);
  }
  monthEdit(id: number): Promise<RegularMonthEdit> { return this.api.request<RegularMonthEdit>(`/billing/edits/${id}`); }
  openMonths(account: string): Promise<RegularOpenMonths[]> { return this.api.request<RegularOpenMonths[]>(`/billing/customers/${encodeURIComponent(account)}/months`); }
  printHeader(): Promise<PdfHeader> { return this.api.request<PdfHeader>('/billing/print-header'); }
  entries(f: PaymentEntryFilter, skip: number, take: number): Promise<PaymentEntryPage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.from) q.set('from', f.from);
    if (f.to) q.set('to', f.to);
    if (f.mode) q.set('mode', f.mode);
    if (f.kind) q.set('kind', f.kind);
    if (f.account) q.set('account', f.account);
    return this.api.request<PaymentEntryPage>(`/billing/entries?${q}`);
  }
  generate(year: number, excludeUnpaid = false): Promise<BillingRun> { return this.api.request<BillingRun>('/billing/runs', { year, excludeUnpaid }); }
  runInactive(id: number, skip: number, take: number): Promise<BillingRunInactivePage> {
    return this.api.request<BillingRunInactivePage>(`/billing/runs/${id}/inactive?skip=${skip}&take=${take}`);
  }
  /** M32: InActive → Active, adding the rows and bills of the billed years they missed (customers.write). */
  reactivate(customerId: number): Promise<CustomerReactivation> { return this.api.request<CustomerReactivation>(`/customers/${customerId}/reactivate`, {}); }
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
  payment(id: number): Promise<RegularPayment> { return this.api.request<RegularPayment>(`/billing/payments/${id}`); }
  receive(input: RegularPaymentInput): Promise<RegularPayment> { return this.api.request<RegularPayment>('/billing/payments', input); }
  reverse(id: number, reason: string): Promise<RegularPayment> { return this.api.request<RegularPayment>(`/billing/payments/${id}/reverse`, { reason }); }
}
