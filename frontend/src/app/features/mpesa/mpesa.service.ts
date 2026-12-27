import { inject, Injectable } from '@angular/core';
import { Api, MpesaMessagePage, MpesaPaymentPage } from '../../api';
import { RegularCustomer, RegularPayment } from '../billing/billing.service';

export interface MpesaMatchCandidate extends RegularCustomer { matchReason: string }
export interface MpesaMatchInput {
  account: string; year: number; month: number; date: string; expectedTransactionNumber: string; expectedAmount: number; expectedMatchRevision: number;
}

export interface PaymentFilter { from: string; to: string; search: string; unmatched: boolean }

/** M28 Match several. month null = each customer's first unpaid month. */
export interface BulkMatchQuery { from: string | null; to: string | null; search: string | null; month: number | null }
export interface BulkMatchRow {
  id: number; transactionNumber: string; entryDate: string | null; payer: string | null; tel: string | null; amount: number | null; fromApi: boolean;
  account: string | null; customerName: string | null; year: number; month: number | null; ready: boolean; reason: string; matchRevision: number;
}
export interface BulkMatchItem { id: number; account: string; month: number | null; expectedTransactionNumber: string; expectedAmount: number; expectedMatchRevision: number }
export interface BulkMatchSkip { id: number; transactionNumber: string; reason: string }
/** receipts: absent when receipts on manual matching are off. */
export interface BulkMatchResult { matched: number; skipped: BulkMatchSkip[]; receipts?: { sending: number; notSent: BulkMatchSkip[] } | null }

/** M09 M-Pesa API: payments (filter, page, Excel, delete unmatched with a reason) and raw messages. */
@Injectable({ providedIn: 'root' })
export class MpesaService {
  private readonly api = inject(Api);
  private static query(f: PaymentFilter): URLSearchParams {
    const q = new URLSearchParams();
    if (f.from) q.set('from', f.from);
    if (f.to) q.set('to', f.to);
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.unmatched) q.set('unmatched', 'true');
    return q;
  }
  payments(f: PaymentFilter, skip: number, take: number): Promise<MpesaPaymentPage> {
    const q = MpesaService.query(f); q.set('skip', String(skip)); q.set('take', String(take));
    return this.api.request<MpesaPaymentPage>(`/mpesa/payments?${q}`);
  }
  exportPayments(f: PaymentFilter): Promise<Blob> { return this.api.download(`/mpesa/payments/export?${MpesaService.query(f)}`); }
  deletePayment(id: number, reason: string): Promise<void> { return this.api.request<void>(`/mpesa/payments/${id}/delete`, { reason }); }
  bulkPreview(q: BulkMatchQuery): Promise<BulkMatchRow[]> { return this.api.request<BulkMatchRow[]>('/mpesa/payments/bulk-match/preview', q); }
  bulkMatch(items: BulkMatchItem[]): Promise<BulkMatchResult> { return this.api.request<BulkMatchResult>('/mpesa/payments/bulk-match', { items }); }
  candidates(id: number): Promise<MpesaMatchCandidate[]> { return this.api.request<MpesaMatchCandidate[]>(`/mpesa/payments/${id}/candidates`); }
  match(id: number, input: MpesaMatchInput): Promise<RegularPayment> { return this.api.request<RegularPayment>(`/mpesa/payments/${id}/match`, input); }
  messages(day: string, search: string, skip: number, take: number): Promise<MpesaMessagePage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (day) q.set('day', day);
    if (search.trim()) q.set('search', search.trim());
    return this.api.request<MpesaMessagePage>(`/mpesa/messages?${q}`);
  }
}
