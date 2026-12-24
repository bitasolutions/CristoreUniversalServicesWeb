import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { ApiError, DashboardAttentionKey, DashboardEstateRow, DashboardView, Estate } from '../../api';
import { businessDate } from '../../core/business-time';
import { IconComponent } from '../../shared/icon.component';
import { BillingService } from '../billing/billing.service';
import { DashboardService } from './dashboard.service';

const MONTHS = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
const MONTH_NAMES = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
/** Below this collection rate an estate is shown in amber (design). */
const RATE_WARNING = 85;
const LINKS: Record<DashboardAttentionKey, { route: string; query?: Record<string, string>; tone: 'red' | 'amber' | 'blue' }> = {
  'mpesa-unmatched': { route: '/mpesa/payments', tone: 'red' },
  'zero-charges': { route: '/customers/billing', tone: 'amber' },
  'estate-no-charges': { route: '/estates', tone: 'amber' },
  'must-change-password': { route: '/users', tone: 'blue' },
  'sms-key': { route: '/settings', tone: 'blue' }
};

/** A round axis maximum (1, 2 or 5 × 10ⁿ steps of three) so the y labels read cleanly. */
function niceMax(value: number): number {
  if (value <= 0) return 3;
  const step = value / 3, power = 10 ** Math.floor(Math.log10(step));
  const unit = [1, 2, 2.5, 5, 10].map(u => u * power).find(u => u >= step) ?? 10 * power;
  return unit * 3;
}
function short(value: number): string {
  if (value >= 1_000_000) return `${+(value / 1_000_000).toFixed(1)}M`;
  if (value >= 1_000) return `${+(value / 1_000).toFixed(1)}k`;
  return String(Math.round(value));
}

/**
 * M23 admin dashboard: what is happening in the company this month. Tiles, billed vs collected by month, what needs attention and
 * collections by estate. Read-only; every figure comes from GET /api/dashboard and matches Who owes and Collections by date.
 */
@Component({
  selector: 'app-dashboard', imports: [DatePipe, DecimalPipe, RouterLink, IconComponent], host: { class: 'workspace-screen' },
  styles: [`
    .tile { background: linear-gradient(135deg, #0b2236 0%, #123a5e 100%); }
    .tile-label { color: #9ec5e8; }
    .bar-billed { background: #cbd5e1; }
    .bar-collected { background: #2563eb; }
    .navy { color: #0b2236; }
  `],
  template: `
    <div class="screen-content flex flex-col gap-3 !pt-3">
      <header class="flex flex-wrap items-center gap-x-4 gap-y-2">
        <h1 class="navy flex items-center gap-2 text-xl font-semibold"><app-icon name="dashboard" class="h-5 w-5 text-blue-600" />Dashboard</h1>
        @if (view(); as v) { <p class="text-sm text-slate-500">Updated {{ v.updatedEat | date: 'd MMM y, HH:mm' }}</p> }
        <div class="ml-auto flex flex-wrap items-center gap-2">
          <label><span class="sr-only">Month</span>
            <select class="w-44" [value]="period()" (change)="setPeriod($any($event.target).value)" [disabled]="loading()">
              @for (p of periods; track p.value) { <option [value]="p.value">{{ p.label }}</option> }
            </select>
          </label>
          <label><span class="sr-only">Estate</span>
            <select class="w-48" [value]="estateId() ?? ''" (change)="setEstate($any($event.target).value)" [disabled]="loading()">
              <option value="">All estates</option>
              @for (e of estates(); track e.id) { <option [value]="e.id">{{ e.name }}</option> }
            </select>
          </label>
          <button type="button" class="secondary" [disabled]="loading()" (click)="load()">{{ loading() ? 'Loading…' : 'Refresh' }}</button>
        </div>
      </header>

      @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }

      @if (view(); as v) {
        <section class="grid grid-cols-2 gap-3 xl:grid-cols-4" aria-label="Summary">
          <div class="tile rounded-lg px-4 py-3 text-white shadow-sm">
            <p class="tile-label text-xs font-semibold tracking-wide uppercase">Active customers</p>
            <p class="mt-1 text-3xl font-semibold tabular-nums">{{ v.tiles.activeCustomers | number }}</p>
            <p class="mt-1 text-sm text-slate-200"><span class="text-emerald-300">+{{ v.tiles.newThisMonth | number }}</span> this month · {{ v.tiles.inactiveCustomers | number }} inactive</p>
          </div>
          <div class="tile rounded-lg px-4 py-3 text-white shadow-sm">
            <p class="tile-label text-xs font-semibold tracking-wide uppercase">Collected in {{ monthName(v.month) }}</p>
            <p class="mt-1 text-3xl font-semibold tabular-nums">{{ v.tiles.collected | number: '1.2-2' }}</p>
            <div class="mt-2 h-1.5 overflow-hidden rounded-full bg-white/20" role="presentation"><div class="h-full rounded-full bg-[#7dbbf0]" [style.width.%]="barWidth(rate(v.tiles.collected, v.tiles.billed))"></div></div>
            <p class="mt-1 text-sm text-slate-200">{{ rateText(v.tiles.collected, v.tiles.billed) }} of {{ v.tiles.billed | number: '1.2-2' }} billed</p>
          </div>
          <div class="tile rounded-lg px-4 py-3 text-white shadow-sm">
            <p class="tile-label text-xs font-semibold tracking-wide uppercase">Outstanding balance</p>
            <p class="mt-1 text-3xl font-semibold tabular-nums">{{ v.tiles.outstanding | number: '1.2-2' }}</p>
            <p class="mt-1 text-sm text-slate-200">Owed by {{ v.tiles.owingCustomers | number }} customers</p>
          </div>
          <div class="tile rounded-lg px-4 py-3 text-white shadow-sm">
            <p class="tile-label text-xs font-semibold tracking-wide uppercase">M-Pesa today</p>
            <p class="mt-1 text-3xl font-semibold tabular-nums">{{ v.tiles.mpesaToday | number: '1.2-2' }}</p>
            <p class="mt-1 text-sm text-slate-200">{{ v.tiles.mpesaTodayCount | number }} payments
              @if (v.tiles.mpesaUnmatchedToday) { · <span class="font-semibold text-amber-300">{{ v.tiles.mpesaUnmatchedToday | number }} unmatched</span> }</p>
          </div>
        </section>

        <div class="grid gap-3 lg:grid-cols-[minmax(0,2fr)_minmax(18rem,1fr)]">
          <section class="rounded-lg border border-slate-200 bg-white px-4 py-3" aria-labelledby="chart-title">
            <div class="flex flex-wrap items-center gap-4">
              <h2 id="chart-title" class="navy text-base font-semibold">Billed vs collected, {{ v.year }}</h2>
              <span class="flex items-center gap-1.5 text-sm text-slate-600"><span class="bar-billed inline-block h-3 w-3 rounded-sm"></span>Billed</span>
              <span class="flex items-center gap-1.5 text-sm text-slate-600"><span class="bar-collected inline-block h-3 w-3 rounded-sm"></span>Collected</span>
            </div>
            <div class="mt-2 flex h-40 gap-2">
              <div class="flex w-10 flex-col justify-between pb-5 text-right text-xs leading-none text-slate-500 tabular-nums" aria-hidden="true">
                @for (t of ticks(); track $index) { <span>{{ t }}</span> }
              </div>
              <div class="flex flex-1 gap-1" role="img" [attr.aria-label]="'Billed and collected by month, ' + v.year">
                @for (m of v.months; track m.month) {
                  <div class="flex flex-1 flex-col" [title]="tooltip(m.month, m.billed, m.collected)">
                    <div class="flex flex-1 items-end justify-center gap-0.5 border-b border-slate-300">
                      <div class="bar-billed w-[38%] max-w-4 rounded-t-sm" [style.height.%]="height(m.billed)"></div>
                      <div class="bar-collected w-[38%] max-w-4 rounded-t-sm" [style.height.%]="height(m.collected)"></div>
                    </div>
                    <span class="h-5 pt-1 text-center text-xs leading-none text-slate-500">{{ monthShort(m.month) }}</span>
                  </div>
                }
              </div>
            </div>
            <p class="mt-2 text-xs text-slate-500">{{ chartNote() }} Hover a month for exact figures.</p>
          </section>

          <section class="flex min-h-0 flex-col rounded-lg border border-slate-200 bg-white" aria-labelledby="attention-title">
            <div class="flex items-center border-b border-slate-200 px-4 py-3">
              <h2 id="attention-title" class="navy text-base font-semibold">Needs attention</h2>
              <span class="ml-auto text-xs text-slate-500">{{ v.attention.length }} {{ v.attention.length === 1 ? 'item' : 'items' }}</span>
            </div>
            @if (v.attention.length) {
              <ul class="min-h-0 flex-1 divide-y divide-slate-100 overflow-auto">
                @for (a of v.attention; track a.key) {
                  <li>
                    <a class="flex items-center gap-3 px-4 py-2.5 text-sm text-slate-700 no-underline hover:bg-blue-50" [routerLink]="link(a.key)">
                      <span class="inline-flex min-w-9 justify-center rounded-md px-1.5 py-0.5 text-xs font-semibold"
                        [class]="tone(a.key)">{{ a.key === 'sms-key' ? '!' : a.count }}</span>
                      <span class="min-w-0 flex-1">{{ a.text }}</span>
                      <span aria-hidden="true" class="text-slate-400">›</span>
                    </a>
                  </li>
                }
              </ul>
            } @else { <p class="px-4 py-6 text-sm text-slate-500">Nothing needs attention.</p> }
          </section>
        </div>

        <section class="flex min-h-44 flex-1 flex-col rounded-lg border border-slate-200 bg-white" aria-labelledby="estates-title">
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1 border-b border-slate-200 px-4 py-2.5">
            <h2 id="estates-title" class="navy text-base font-semibold">Collections by estate</h2>
            <span class="text-sm text-slate-500">{{ monthName(v.month) }} {{ v.year }} · rates below {{ warning }}% in amber</span>
            <button type="button" class="secondary ml-auto inline-flex items-center gap-1" [disabled]="exporting()" (click)="export()">
              <app-icon name="download" class="h-4 w-4" />{{ exporting() ? 'Exporting…' : 'Export to Excel' }}</button>
          </div>
          @if (exportError()) { <p role="alert" class="error-notice mx-4 mt-2">{{ exportError() }}</p> }
          <div class="min-h-0 flex-1 overflow-auto">
            <table class="w-full min-w-[760px] text-sm">
              <thead class="sticky top-0 z-10 bg-slate-50 text-xs tracking-wide text-slate-500 uppercase">
                <tr>
                  <th scope="col" class="px-4 py-2 text-left font-semibold">Estate</th>
                  <th scope="col" class="px-3 py-2 text-right font-semibold">Customers</th>
                  <th scope="col" class="px-3 py-2 text-right font-semibold">Billed ({{ monthShort(v.month) }})</th>
                  <th scope="col" class="px-3 py-2 text-right font-semibold">Collected ({{ monthShort(v.month) }})</th>
                  <th scope="col" class="px-3 py-2 text-left font-semibold">Collection rate</th>
                  <th scope="col" class="px-4 py-2 text-right font-semibold">Outstanding</th>
                </tr>
              </thead>
              <tbody class="divide-y divide-slate-100">
                @for (r of v.estates; track r.estateId ?? r.name) {
                  <tr [class.bg-amber-50]="empty(r)">
                    <td class="px-4 py-2 font-medium text-slate-800">{{ r.name }}</td>
                    @if (empty(r)) {
                      <td class="px-3 py-2 text-right">-</td><td class="px-3 py-2 text-right">-</td><td class="px-3 py-2 text-right">-</td>
                      <td class="px-3 py-2">-</td><td class="px-4 py-2 text-right">-</td>
                    } @else {
                      <td class="px-3 py-2 text-right tabular-nums">{{ r.customers | number }}</td>
                      <td class="px-3 py-2 text-right tabular-nums">{{ r.billed | number: '1.2-2' }}</td>
                      <td class="px-3 py-2 text-right tabular-nums">{{ r.collected | number: '1.2-2' }}</td>
                      <td class="px-3 py-2">
                        @if (r.billed > 0) {
                          @let pct = rate(r.collected, r.billed) ?? 0;
                          <div class="flex items-center gap-2">
                            <div class="h-1.5 w-32 overflow-hidden rounded-full bg-slate-100"><div class="h-full rounded-full" [class]="pct < warning ? 'bg-amber-500' : 'bg-blue-600'" [style.width.%]="barWidth(pct)"></div></div>
                            <span class="tabular-nums" [class]="pct < warning ? 'font-medium text-amber-700' : 'text-slate-700'">{{ pct | number: '1.0-0' }}%</span>
                          </div>
                        } @else { <span class="text-slate-400">-</span> }
                      </td>
                      <td class="px-4 py-2 text-right tabular-nums">{{ r.outstanding | number: '1.2-2' }}</td>
                    }
                  </tr>
                }
              </tbody>
              <tfoot class="sticky bottom-0 border-t border-slate-300 bg-white font-semibold text-slate-800">
                <tr>
                  <td class="px-4 py-2">Total</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ v.total.customers | number }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ v.total.billed | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ v.total.collected | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 tabular-nums">{{ rateText(v.total.collected, v.total.billed) }}</td>
                  <td class="px-4 py-2 text-right tabular-nums">{{ v.total.outstanding | number: '1.2-2' }}</td>
                </tr>
              </tfoot>
            </table>
          </div>
        </section>
      } @else if (loading()) {
        <p class="py-10 text-center text-sm text-slate-500" role="status">Loading the dashboard…</p>
      }
    </div>`
})
export class DashboardComponent implements OnInit {
  private readonly dashboard = inject(DashboardService);
  private readonly billing = inject(BillingService);
  readonly warning = RATE_WARNING;
  private readonly today = businessDate();
  /** This year's months up to now, then last year's: the newest first. */
  readonly periods = (() => {
    const year = Number(this.today.slice(0, 4)), month = Number(this.today.slice(5, 7));
    const list: { value: string; label: string }[] = [];
    for (let y = year, m = month, i = 0; i < 24; i++) {
      list.push({ value: `${y}-${String(m).padStart(2, '0')}`, label: `${MONTH_NAMES[m - 1]} ${y}` });
      if (--m === 0) { m = 12; y--; }
    }
    return list;
  })();
  readonly period = signal(this.periods[0].value);
  readonly estateId = signal<number | null>(null);
  readonly estates = signal<Estate[]>([]);
  readonly view = signal<DashboardView | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly exporting = signal(false);
  readonly exportError = signal('');
  private ticket = 0;

  private readonly axisMax = computed(() => niceMax(Math.max(0, ...(this.view()?.months ?? []).flatMap(m => [m.billed, m.collected]))));
  readonly ticks = computed(() => { const max = this.axisMax(); return [max, max * 2 / 3, max / 3, 0].map(short); });
  readonly chartNote = computed(() => {
    const v = this.view(); if (!v) return '';
    const current = `${v.year}-${String(v.month).padStart(2, '0')}` === this.today.slice(0, 7);
    return current ? `${MONTH_NAMES[v.month - 1]} is month to date.` : '';
  });

  ngOnInit(): void {
    void this.load();
    void this.billing.estateOptions().then(e => this.estates.set(e), () => this.estates.set([]));
  }

  private filter() {
    const [year, month] = this.period().split('-').map(Number);
    return { year, month, estateId: this.estateId() };
  }

  async load(): Promise<void> {
    const ticket = ++this.ticket;
    this.loading.set(true); this.error.set('');
    try {
      const v = await this.dashboard.load(this.filter());
      if (ticket === this.ticket) this.view.set(v);
    } catch (e) {
      if (ticket === this.ticket) this.error.set(e instanceof ApiError ? (e.detail || e.message) : 'The dashboard could not be loaded.');
    } finally { if (ticket === this.ticket) this.loading.set(false); }
  }

  setPeriod(value: string): void { this.period.set(value); void this.load(); }
  setEstate(value: string): void { this.estateId.set(value ? Number(value) : null); void this.load(); }

  async export(): Promise<void> {
    if (this.exporting()) return;
    this.exporting.set(true); this.exportError.set('');
    try {
      const f = this.filter();
      const url = URL.createObjectURL(await this.dashboard.exportEstates(f));
      const a = document.createElement('a');
      a.href = url; a.download = `Dashboard-${f.year}${String(f.month).padStart(2, '0')}.xlsx`;
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (e) {
      this.exportError.set(e instanceof ApiError ? (e.detail || e.message) : 'The Excel file could not be created.');
    } finally { this.exporting.set(false); }
  }

  monthName(m: number): string { return MONTH_NAMES[m - 1]; }
  monthShort(m: number): string { return MONTHS[m - 1]; }
  height(value: number): number { return Math.min(100, value / this.axisMax() * 100); }
  rate(collected: number, billed: number): number | null { return billed > 0 ? collected / billed * 100 : null; }
  rateText(collected: number, billed: number): string { const r = this.rate(collected, billed); return r === null ? '-' : `${Math.round(r)}%`; }
  barWidth(pct: number | null): number { return Math.max(0, Math.min(100, pct ?? 0)); }
  empty(r: DashboardEstateRow): boolean { return !r.customers && !r.billed && !r.collected && !r.outstanding; }
  link(key: DashboardAttentionKey): string { return LINKS[key].route; }
  tone(key: DashboardAttentionKey): string {
    return { red: 'bg-red-50 text-red-700', amber: 'bg-amber-50 text-amber-700', blue: 'bg-blue-50 text-blue-700' }[LINKS[key].tone];
  }
  tooltip(month: number, billed: number, collected: number): string {
    const f = (n: number) => n.toLocaleString('en-KE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    return `${MONTH_NAMES[month - 1]}: billed ${f(billed)}, collected ${f(collected)}`;
  }
}
