import { inject, Injectable } from '@angular/core';
import { Api, MpesaMessagePage, MpesaPaymentPage } from '../../api';
import { RegularCustomer, RegularPayment } from '../billing/billing.service';

export interface MpesaMatchCandidate extends RegularCustomer { matchReason: string }
export interface MpesaMatchInput {
  account: string; year: number; month: number; date: string; expectedTransactionNumber: string; expectedAmount: number; expectedMatchRevision: number;
}

export interface PaymentFilter { from: string; to: string; search: string; unmatched: boolean }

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
  candidates(id: number): Promise<MpesaMatchCandidate[]> { return this.api.request<MpesaMatchCandidate[]>(`/mpesa/payments/${id}/candidates`); }
  match(id: number, input: MpesaMatchInput): Promise<RegularPayment> { return this.api.request<RegularPayment>(`/mpesa/payments/${id}/match`, input); }
  messages(day: string, search: string, skip: number, take: number): Promise<MpesaMessagePage> {
    const q = new URLSearchParams({ skip: String(skip), take: String(take) });
    if (day) q.set('day', day);
    if (search.trim()) q.set('search', search.trim());
    return this.api.request<MpesaMessagePage>(`/mpesa/messages?${q}`);
  }
}
