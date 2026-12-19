import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BillingRun, BillingService } from './billing.service';
import { RunDialogComponent } from './run-dialog.component';

const PAGE = 15;

/** M13 billing runs, newest first: who generated which year, when, and what it added. A row opens its per-customer lines. */
@Component({
  selector: 'app-billing-runs-tab', imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent, RunDialogComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 items-end gap-2 px-4 pb-3">
      <p class="text-sm text-slate-600">Every Generate is recorded here with the customers it billed. Nothing in a run is ever changed.</p>
      <button type="button" class="secondary ml-auto" [disabled]="loading()" (click)="reload()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Billing runs">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Billing runs table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading runs…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">No year has been generated from the web yet.</p>
        } @else {
          <table class="w-full min-w-[760px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="w-20 px-3 py-2">Year</th><th scope="col" class="w-44 px-3 py-2">When</th><th scope="col" class="px-3 py-2">By</th>
                <th scope="col" class="w-24 px-3 py-2 text-right">Customers</th><th scope="col" class="w-24 px-3 py-2 text-right">New rows</th>
                <th scope="col" class="w-24 px-3 py-2 text-right">Bills</th><th scope="col" class="w-32 px-3 py-2 text-right">Total B/F</th>
                <th scope="col" class="w-12 px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (r of items(); track r.id) {
                <tr class="cursor-pointer border-t border-slate-100 hover:bg-blue-50/60" (click)="view(r.id)">
                  <td class="px-3 py-2 font-semibold">{{ r.year }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ r.recordedUtc + 'Z' | date: 'dd MMM yyyy HH:mm' }}</td>
                  <td class="max-w-0 truncate px-3 py-2">{{ r.username }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ r.customers | number }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ r.rowsCreated | number }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ r.billLines | number }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ r.totalBf | number: '1.2-2' }}</td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="$event.stopPropagation(); view(r.id)" title="View" [attr.aria-label]="'View run ' + r.id"><app-icon name="view" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-billing-run-dialog [open]="open()" [runId]="runId()" (closed)="open.set(false)" />
  `
})
export class RunsTabComponent implements OnInit {
  private readonly billing = inject(BillingService);
  readonly items = signal<BillingRun[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly open = signal(false);
  readonly runId = signal<number | null>(null);
  private request = 0;

  ngOnInit(): void { void this.reload(); }
  view(id: number): void { this.runId.set(id); this.open.set(true); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.billing.runs(skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Runs could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
