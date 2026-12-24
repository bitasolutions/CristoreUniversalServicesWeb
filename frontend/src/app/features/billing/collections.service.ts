import { inject, Injectable } from '@angular/core';
import { Api } from '../../api';

export interface CollectionRow {
  id: number; entryDate: string; date: string; account: string | null; name: string | null; estateName: string | null; paidMonth: string | null;
  mode: string; reference: string | null; mpesaDate: string | null; amount: number; username: string;
}
export interface CollectionDay { date: string; count: number; amount: number }
export interface CollectionMode { mode: string; count: number; amount: number }
export interface CollectionsPage {
  from: string; to: string; estateId: number | null; estateName: string | null; search: string; mode: string | null;
  items: CollectionRow[]; total: number; totalAmount: number; byDay: CollectionDay[]; byMode: CollectionMode[]; complete: boolean;
}
export interface CollectionFilters { from: string; to: string; estateId: number | null; mode: string; search: string }

/** M20 Collections by date: every recorded payment (desktop and web) by entry date. */
@Injectable({ providedIn: 'root' })
export class CollectionsService {
  private readonly api = inject(Api);
  get(f: CollectionFilters, skip = 0, all = false): Promise<CollectionsPage> {
    const q = new URLSearchParams({ from: f.from, to: f.to, skip: String(skip), take: '15', all: String(all) });
    if (f.estateId !== null) q.set('estateId', String(f.estateId));
    if (f.mode) q.set('mode', f.mode);
    if (f.search.trim()) q.set('search', f.search.trim());
    return this.api.request<CollectionsPage>(`/billing/collections?${q}`);
  }
}
