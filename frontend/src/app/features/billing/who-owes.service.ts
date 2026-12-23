import { inject, Injectable } from '@angular/core';
import { Api } from '../../api';

export interface DebtRow {
  rowId: number; account: string; name: string; contact: string | null; houseNo: string | null; estateName: string | null;
  paymentPeriod: number; startingMonth: number; charges: number; bf: number; paid: number; balance: number;
}
export interface DebtPage {
  year: number; upToMonth: number; asOf: string; estateId: number | null; estateName: string | null; search: string; balanceFilter: string;
  paymentPeriod: number | null; items: DebtRow[]; total: number; totalBf: number; totalPaid: number; totalBalance: number;
  totalOwing: number; totalCredit: number; complete: boolean;
}
export interface DebtFilters {
  year: number; estateId: number | null; search: string; balance: string; period: number | null; sort: string; descending: boolean; groupByEstate: boolean;
}
@Injectable({ providedIn: 'root' })
export class WhoOwesService {
  private readonly api = inject(Api);
  get(f: DebtFilters, skip = 0, all = false): Promise<DebtPage> {
    const q = new URLSearchParams({ year: String(f.year), balance: f.balance, skip: String(skip), take: '15', all: String(all), descending: String(f.descending), groupByEstate: String(f.groupByEstate) });
    if (f.estateId !== null) q.set('estateId', String(f.estateId));
    if (f.period !== null) q.set('period', String(f.period));
    if (f.search.trim()) q.set('search', f.search.trim());
    if (f.sort) q.set('sort', f.sort);
    return this.api.request<DebtPage>(`/billing/who-owes?${q}`);
  }
}