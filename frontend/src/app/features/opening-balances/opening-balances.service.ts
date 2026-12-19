import { inject, Injectable } from '@angular/core';
import { Api, BalancePage, BalanceRow, BalanceSnapshot, Estate } from '../../api';

/** M05 opening balances API (canonical dbo.balance, one year row at a time). The server validates, locks, audits with the reason. */
@Injectable({ providedIn: 'root' })
export class OpeningBalancesService {
  private readonly api = inject(Api);
  years(): Promise<number[]> { return this.api.request<number[]>('/opening-balances/years'); }
  estateOptions(): Promise<Estate[]> { return this.api.request<Estate[]>('/opening-balances/estate-options'); }
  list(year: number, search: string, estateId: number | null, skip: number, take: number): Promise<BalancePage> {
    const query = new URLSearchParams({ year: String(year), skip: String(skip), take: String(take) });
    if (search.trim()) query.set('search', search.trim());
    if (estateId !== null) query.set('estateId', String(estateId));
    return this.api.request<BalancePage>(`/opening-balances?${query}`);
  }
  get(id: number): Promise<BalanceRow> { return this.api.request<BalanceRow>(`/opening-balances/${id}`); }
  changeOpening(id: number, original: BalanceSnapshot, annual: number, bf: number, charges: number, reason: string): Promise<BalanceRow> {
    return this.api.request<BalanceRow>(`/opening-balances/${id}/opening`, { original, annual, bf, charges, reason }, 'PUT');
  }
  changeCharges(id: number, original: BalanceSnapshot, charges: number, reason: string): Promise<BalanceRow> {
    return this.api.request<BalanceRow>(`/opening-balances/${id}/charges`, { original, charges, reason }, 'PUT');
  }
}
