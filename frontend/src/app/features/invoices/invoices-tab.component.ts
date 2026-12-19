import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { isoDate, monthAgo } from '../accounts/accounts.service';
import { InvoiceDialogComponent } from './invoice-dialog.component';
import { Invoice, InvoiceFilter, INVOICE_STATUS_CLASS, InvoicesService } from './invoices.service';

const PAGE = 15;

/** M12 invoices list: filters, totals, New invoice (credit customers only) and View (print, cancel). */
@Component({
  selector: 'app-invoices-tab', imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent, InvoiceDialogComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-36 text-xs">From<input class="mt-0.5" type="date" [value]="filter().from" [max]="filter().to || today" (change)="set({ from: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">To<input class="mt-0.5" type="date" [value]="filter().to" [min]="filter().from" [max]="today" (change)="set({ to: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">Status
        <select class="mt-0.5" (change)="set({ status: $any($event.target).value })">
          <option value="all">All</option><option value="unpaid">Not fully paid</option><option value="overdue">Overdue</option>
          <option value="paid">Paid</option><option value="cancelled">Cancelled</option>
        </select>
      </label>
      <label class="min-w-40 flex-1 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Invoice no, customer, account" [value]="filter().search" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" />
      </label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
      @if (canWrite()) { <button type="button" class="primary" (click)="openInvoice(null)">New invoice</button> }
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Invoices list">
      <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
        <span>Invoices: <strong class="tabular-nums">{{ total() ?? '-' }}</strong></span>
        <span>Invoiced: <strong class="tabular-nums">{{ totalAmount() | number: '1.2-2' }}</strong></span>
        <span>Still owed: <strong class="tabular-nums" [class.text-red-700]="totalBalance() > 0">{{ totalBalance() | number: '1.2-2' }}</strong></span>
      </div>
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Invoices table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading invoices…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">No invoices for these filters.@if (canWrite()) { Use <strong>New invoice</strong> to bill a credit customer.}</p>
        } @else {
          <table class="w-full min-w-[820px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="w-28 px-3 py-2">No.</th><th scope="col" class="w-28 px-3 py-2">Date</th><th scope="col" class="px-3 py-2">Customer</th>
                <th scope="col" class="w-28 px-3 py-2">Due</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Total</th><th scope="col" class="w-28 px-3 py-2 text-right">Paid</th><th scope="col" class="w-28 px-3 py-2 text-right">Balance</th>
                <th scope="col" class="w-24 px-3 py-2">Status</th><th scope="col" class="w-12 px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (i of items(); track i.id) {
                <tr class="cursor-pointer border-t border-slate-100 hover:bg-blue-50/60" (click)="openInvoice(i.id)">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ i.number }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ i.date | date: 'dd MMM yyyy' }}</td>
                  <td class="max-w-0 truncate px-3 py-2" [title]="i.customerName + ' · ' + i.customerAccount">{{ i.customerName }} <span class="text-slate-500">· {{ i.customerAccount }}</span></td>
                  <td class="whitespace-nowrap px-3 py-2">{{ i.dueDate | date: 'dd MMM yyyy' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ i.total | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ i.paid | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right font-semibold tabular-nums">{{ i.status === 'Cancelled' ? '-' : (i.balance | number: '1.2-2') }}</td>
                  <td class="px-3 py-2"><span class="rounded px-1.5 py-0.5 text-xs" [class]="statusClass[i.status]">{{ i.status }}</span></td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="$event.stopPropagation(); openInvoice(i.id)" title="View" [attr.aria-label]="'View invoice ' + i.number">
                      <app-icon name="view" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-invoice-dialog [open]="dialogOpen()" [invoiceId]="selectedId()" [canWrite]="canWrite()" (saved)="changed = true" (closed)="closeDialog()" />
  `
})
export class InvoicesTabComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly invoices = inject(InvoicesService);
  readonly statusClass = INVOICE_STATUS_CLASS;
  readonly today = isoDate();
  readonly canWrite = computed(() => this.auth.can('invoices.write'));
  readonly filter = signal<InvoiceFilter>({ search: '', status: 'all', from: monthAgo(), to: isoDate() });
  readonly items = signal<Invoice[]>([]);
  readonly total = signal<number | null>(null);
  readonly totalAmount = signal(0);
  readonly totalBalance = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly dialogOpen = signal(false);
  readonly selectedId = signal<number | null>(null);
  changed = false;
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  set(change: Partial<InvoiceFilter>): void { this.filter.update(f => ({ ...f, ...change })); void this.reload(); }
  onSearch(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.set({ search: value }), 300); }
  openInvoice(id: number | null): void { this.selectedId.set(id); this.changed = false; this.dialogOpen.set(true); }
  closeDialog(): void { this.dialogOpen.set(false); if (this.changed) void this.reload(); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.invoices.invoices(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total); this.totalAmount.set(page.totalAmount); this.totalBalance.set(page.totalBalance);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Invoices could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
