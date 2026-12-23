import { inject, Injectable } from '@angular/core';
import { Api } from '../../api';

export interface CustomerStatementLine {
  id: number; number: string; date: string; entryDate: string | null; amount: number; paid: number;
  memo: string | null; comment: string | null; opening: boolean; receiptDate: string | null; receiptMatches: number;
}
export interface CustomerStatementPage {
  account: string; name: string; estateName: string | null; houseNo: string | null; year: number;
  items: CustomerStatementLine[]; total: number; totalAmount: number; totalPaid: number;
}

export interface EstateStatementPage {
  estateId: number; estateName: string; year: number; items: CustomerStatementPage[];
  total: number; totalEntries: number; totalAmount: number; totalPaid: number; complete: boolean;
}

@Injectable({ providedIn: 'root' })
export class StatementsService {
  private readonly api = inject(Api);
  estate(estateId: number, year: number, skip = 0, all = false): Promise<EstateStatementPage> {
    const q = new URLSearchParams({ estateId: String(estateId), year: String(year), skip: String(skip), take: '15', all: String(all) });
    return this.api.request<EstateStatementPage>(`/billing/estate-statements?${q}`);
  }
  years(account: string): Promise<number[]> {
    return this.api.request<number[]>(`/billing/statements/${encodeURIComponent(account)}/years`);
  }
  get(account: string, year: number, skip = 0, all = false): Promise<CustomerStatementPage> {
    const q = new URLSearchParams({ year: String(year), skip: String(skip), take: '15', all: String(all) });
    return this.api.request<CustomerStatementPage>(`/billing/statements/${encodeURIComponent(account)}?${q}`);
  }
}