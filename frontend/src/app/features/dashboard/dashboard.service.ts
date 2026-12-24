import { inject, Injectable } from '@angular/core';
import { Api, DashboardView } from '../../api';

export interface DashboardFilter { year: number; month: number; estateId: number | null }

/** M23 admin dashboard API (admins only; the server refuses everyone else). */
@Injectable({ providedIn: 'root' })
export class DashboardService {
  private readonly api = inject(Api);
  private static query(f: DashboardFilter): string {
    const p = new URLSearchParams({ year: String(f.year), month: String(f.month) });
    if (f.estateId) p.set('estateId', String(f.estateId));
    return p.toString();
  }
  load(f: DashboardFilter): Promise<DashboardView> { return this.api.request<DashboardView>(`/dashboard?${DashboardService.query(f)}`); }
  exportEstates(f: DashboardFilter): Promise<Blob> { return this.api.download(`/dashboard/estates/export?${DashboardService.query(f)}`); }
}
