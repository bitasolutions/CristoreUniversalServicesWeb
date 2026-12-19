import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, OnDestroy, output, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BillingRun, BillingRunLine, BillingService, MONTHS } from './billing.service';

const PAGE = 15;

/** M13 one billing run: its totals and, per customer, the row and bills it added with the figures the brought-forward came from. */
@Component({
  selector: 'app-billing-run-dialog', imports: [DialogComponent, RecordsPagerComponent, DecimalPipe, DatePipe],
  template: `
    <app-dialog [open]="open()" [busy]="false" [extraWide]="true" (dismissed)="closed.emit()" [title]="run() ? 'Billing run · ' + run()!.year : 'Billing run'"
      [description]="run() ? 'By ' + run()!.username + ' · ' + (run()!.recordedUtc + 'Z' | date: 'dd MMM yyyy HH:mm') : ''">
      @if (run(); as r) {
        <div class="mb-3 flex flex-wrap gap-x-6 gap-y-1 rounded-md border border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <span>Customers: <strong>{{ r.customers | number }}</strong></span><span>New rows: <strong>{{ r.rowsCreated | number }}</strong></span>
          <span>Bills: <strong>{{ r.billLines | number }}</strong></span><span>Total B/F: <strong class="tabular-nums">{{ r.totalBf | number: '1.2-2' }}</strong></span>
        </div>
      }
      <label class="mb-2 block text-xs">Search<input class="mt-0.5" type="search" placeholder="Account or name" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" /></label>
      <div class="overflow-hidden rounded-md border border-slate-300">
        <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
        <div class="max-h-[50vh] overflow-auto">
          @if (error()) { <p class="p-4 text-sm text-red-800" role="alert">{{ error() }}</p> }
          @else if (loading() && items().length === 0) { <p class="p-6 text-center text-sm text-slate-500" role="status">Loading…</p> }
          @else if (items().length === 0) { <p class="p-6 text-center text-sm text-slate-500">No customers match.</p> }
          @else {
            <table class="w-full min-w-[980px] border-collapse text-sm">
              <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
                <tr><th scope="col" class="px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Row</th>
                  <th scope="col" class="px-3 py-2 text-right">Bills</th><th scope="col" class="px-3 py-2">From</th>
                  <th scope="col" class="px-3 py-2 text-right">Prev. charges</th><th scope="col" class="px-3 py-2 text-right">Prev. B/F</th>
                  <th scope="col" class="px-3 py-2 text-right">Prev. received</th><th scope="col" class="px-3 py-2 text-right">New B/F</th><th scope="col" class="px-3 py-2">Check</th></tr>
              </thead>
              <tbody>
                @for (l of items(); track l.account) {
                  <tr class="border-t border-slate-100">
                    <td class="whitespace-nowrap px-3 py-1.5 font-semibold">{{ l.account }}</td>
                    <td class="max-w-48 truncate px-3 py-1.5">{{ l.name }}</td>
                    <td class="whitespace-nowrap px-3 py-1.5">{{ l.rowCreated ? 'Added' : 'Existing' }} #{{ l.balanceId }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.billLines }}</td>
                    <td class="px-3 py-1.5">{{ months[l.startingMonth - 1] }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.previousCharges === null ? '-' : (l.previousCharges | number: '1.2-2') }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.previousBf === null ? '-' : (l.previousBf | number: '1.2-2') }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.previousReceived === null ? '-' : (l.previousReceived | number: '1.2-2') }}</td>
                    <td class="px-3 py-1.5 text-right font-semibold tabular-nums">{{ l.newBf | number: '1.2-2' }}</td>
                    <td class="px-3 py-1.5 text-xs">{{ l.flags }}</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </div>
      </div>
      <div dialog-actions><button type="button" class="cancel-button" (click)="closed.emit()" data-dialog-initial-focus>Close</button></div>
    </app-dialog>`
})
export class RunDialogComponent implements OnDestroy {
  private readonly billing = inject(BillingService);
  readonly open = input(false);
  readonly runId = input<number | null>(null);
  readonly closed = output<void>();
  readonly months = MONTHS;
  readonly run = signal<BillingRun | null>(null);
  readonly items = signal<BillingRunLine[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  private search = '';
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    effect(() => { if (this.open()) { this.runId(); untracked(() => { this.search = ''; this.run.set(null); void this.fetch(0); }); } });
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }
  onSearch(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => { this.search = value; void this.fetch(0); }, 300); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const id = this.runId(); if (id === null) return;
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.billing.run(id, this.search, skip, PAGE);
      if (ticket !== this.request) return;
      this.run.set(page.run);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'The run could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
