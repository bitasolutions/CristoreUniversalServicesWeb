import { DecimalPipe } from '@angular/common';
import { Component, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError, Estate } from '../../api';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { CustomersService } from '../customers/customers.service';
import { AccountsService, Receivable } from './accounts.service';

const PAGE = 15;

/** M11 accounts receivable (read-only): customers whose current balance is owed, largest first, with the total. */
@Component({
  selector: 'app-receivables-tab', imports: [DecimalPipe, RecordsPagerComponent], host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <div class="rounded-md border border-slate-300 bg-white px-4 py-2"><p class="text-xs text-slate-500">Customers owe</p><p class="text-lg font-semibold tabular-nums">{{ totalBalance() | number: '1.2-2' }}</p></div>
      <label class="ml-auto w-48 text-xs">Estate
        <select class="mt-0.5" (change)="estateId.set($any($event.target).value ? +$any($event.target).value : null); reload()">
          <option value="">All estates</option>@for (e of estates(); track e.id) { <option [value]="e.id">{{ e.name }}</option> }
        </select>
      </label>
      <label class="w-64 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Name, account, house, phone" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" />
      </label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Receivables">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Receivables table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">No customer owes anything for these filters.</p>
        } @else {
          <table class="w-full min-w-[720px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Customer</th><th scope="col" class="px-3 py-2">Phone</th>
                <th scope="col" class="px-3 py-2">Estate</th><th scope="col" class="px-3 py-2">House</th><th scope="col" class="px-3 py-2 text-right">Owes</th></tr>
            </thead>
            <tbody>
              @for (r of items(); track r.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ r.account }}</td>
                  <td class="max-w-56 truncate px-3 py-2" [title]="r.name">{{ r.name }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ r.contact || '-' }}</td>
                  <td class="max-w-40 truncate px-3 py-2">{{ r.estateName || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ r.houseNo || '-' }}</td>
                  <td class="px-3 py-2 text-right font-semibold tabular-nums">{{ r.balance | number: '1.2-2' }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
  `
})
export class ReceivablesTabComponent implements OnInit, OnDestroy {
  private readonly accounts = inject(AccountsService);
  private readonly customers = inject(CustomersService);
  readonly estates = signal<Estate[]>([]);
  readonly estateId = signal<number | null>(null);
  readonly items = signal<Receivable[]>([]);
  readonly total = signal<number | null>(null);
  readonly totalBalance = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  private search = '';
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void {
    void this.customers.estateOptions().then(e => this.estates.set(e)).catch(() => undefined);
    void this.reload();
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }
  onSearch(value: string): void { this.search = value; clearTimeout(this.timer); this.timer = setTimeout(() => void this.reload(), 300); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.accounts.receivables(this.search, this.estateId(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total); this.totalBalance.set(page.totalBalance);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Receivables could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
