import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { isoDate, monthAgo } from '../accounts/accounts.service';
import { IncomeFilter, IncomeLine, IncomePage, MoneyAccount, MoneyService } from './money.service';

const PAGE = 15;

/** M13 Accounts › Income: every payment received into the money accounts (regular customers and invoices), net of reversals. */
@Component({
  selector: 'app-income', imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 items-center gap-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="bank" class="h-6 w-6 text-blue-700" />Income</h1>
    </header>
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-36 text-xs">From<input class="mt-0.5" type="date" [value]="filter().from" [max]="filter().to || today" (change)="set({ from: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">To<input class="mt-0.5" type="date" [value]="filter().to" [min]="filter().from" [max]="today" (change)="set({ to: $any($event.target).value })" /></label>
      <label class="w-44 text-xs">Account
        <select class="mt-0.5" (change)="set({ accountId: $any($event.target).value ? +$any($event.target).value : null })">
          <option value="">All accounts</option>
          @for (a of accounts(); track a.id) { <option [value]="a.id">{{ a.name }}</option> }
        </select>
      </label>
      <label class="w-44 text-xs">Source
        <select class="mt-0.5" (change)="set({ source: $any($event.target).value })">
          <option value="">All income</option><option value="regular">Regular payments</option><option value="invoice">Invoice payments</option>
        </select>
      </label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Income list">
      @if (page(); as p) {
        <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <span>Total income: <strong class="tabular-nums">{{ p.totalAmount | number: '1.2-2' }}</strong></span>
          @for (a of p.byAccount; track a.accountName) { <span>{{ a.accountName }}: <strong class="tabular-nums">{{ a.amount | number: '1.2-2' }}</strong></span> }
        </div>
      }
      <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Income table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading income…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">No income for these filters. Income is recorded from the web go-live date.</p>
        } @else {
          <table class="w-full min-w-[820px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="w-28 px-3 py-2">Date</th><th scope="col" class="w-36 px-3 py-2">Account</th><th scope="col" class="w-36 px-3 py-2">Source</th>
                <th scope="col" class="px-3 py-2">Description</th><th scope="col" class="w-28 px-3 py-2 text-right">Amount</th><th scope="col" class="w-28 px-3 py-2">By</th></tr>
            </thead>
            <tbody>
              @for (l of items(); track l.id) {
                <tr class="border-t border-slate-100">
                  <td class="whitespace-nowrap px-3 py-2">{{ l.date | date: 'dd MMM yyyy' }}</td>
                  <td class="max-w-0 truncate px-3 py-2">{{ l.accountName }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ l.source }}</td>
                  <td class="max-w-0 truncate px-3 py-2" [title]="l.description">{{ l.description }}</td>
                  <td class="px-3 py-2 text-right tabular-nums" [class.text-red-700]="l.amount < 0">{{ l.amount | number: '1.2-2' }}</td>
                  <td class="max-w-0 truncate px-3 py-2">{{ l.username }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
  `
})
export class IncomeComponent implements OnInit {
  private readonly money = inject(MoneyService);
  readonly today = isoDate();
  readonly filter = signal<IncomeFilter>({ from: monthAgo(), to: isoDate(), accountId: null, source: '' });
  readonly accounts = signal<MoneyAccount[]>([]);
  readonly page = signal<IncomePage | null>(null);
  readonly items = signal<IncomeLine[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  private request = 0;

  ngOnInit(): void {
    void this.money.accounts().then(a => this.accounts.set(a), () => this.accounts.set([]));
    void this.reload();
  }
  set(change: Partial<IncomeFilter>): void { this.filter.update(f => ({ ...f, ...change })); void this.reload(); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.page.set(null); }
    try {
      const page = await this.money.income(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.page.set(page);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'Income could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
