import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError, MpesaPayment } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { monthAgo } from '../accounts/accounts.service';
import { RegularPayment } from '../billing/billing.service';
import { RegularPaymentDialogComponent } from '../billing/regular-payment-dialog.component';
import { MpesaDeleteDialogComponent } from './mpesa-delete-dialog.component';
import { MpesaMatchDialogComponent } from './mpesa-match-dialog.component';
import { MpesaBulkMatchDialogComponent } from './mpesa-bulk-match-dialog.component';
import { MpesaService, PaymentFilter } from './mpesa.service';

const PAGE = 15;
export const localDay = (d = new Date()) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;

/**
 * Port of desktop ProcessedMpesa: entry-date range (one month ago to today by default; no future dates), customer search (also trx number and tel), "Unmatched only",
 * Excel export, delete. Server-side paging with the filter's total amount. Delete: unmatched payments only, with a reason (owner).
 */
@Component({
  selector: 'app-mpesa-payments', imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent, MpesaDeleteDialogComponent, MpesaMatchDialogComponent, MpesaBulkMatchDialogComponent, RegularPaymentDialogComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-36 text-xs text-slate-600">From<input class="mt-1" type="date" [value]="from()" [max]="to() || today" (change)="setFrom($any($event.target).value)" /></label>
      <label class="w-36 text-xs text-slate-600">To<input class="mt-1" type="date" [value]="to()" [min]="from() || null" [max]="today" (change)="setTo($any($event.target).value)" /></label>
      <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search payments</span>
        <input type="search" placeholder="Customer, trx number or tel" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
      </label>
      <label class="flex items-center gap-2 py-2 text-sm"><input type="checkbox" class="h-4 w-4" [checked]="unmatched()" (change)="setUnmatched($any($event.target).checked)" />Unmatched only</label>
      <div class="ml-auto flex gap-2">
        @if (canMatch()) { <button type="button" class="primary" (click)="receiptNotice.set(null); bulkOpen.set(true)">Match several</button> }
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
        <button type="button" class="secondary inline-flex items-center gap-1" [disabled]="exporting() || !total()" (click)="export()">
          <app-icon name="download" class="h-4 w-4" />{{ exporting() ? 'Exporting…' : 'Excel' }}
        </button>
      </div>
    </div>
    @if (exportError()) { <p role="alert" class="error-notice mx-4 mb-3">{{ exportError() }}</p> }
    @if (receiptNotice(); as n) {
      <div class="mx-4 mb-3 flex items-center gap-3 rounded-md border px-3 py-2 text-sm" role="status"
        [class]="n.sending ? 'border-emerald-200 bg-emerald-50 text-emerald-800' : 'border-amber-200 bg-amber-50 text-amber-900'">
        <span class="min-w-0 flex-1">{{ n.text }}</span>
        <button type="button" class="rounded px-2 text-base leading-none hover:bg-black/5" aria-label="Dismiss" (click)="receiptNotice.set(null)">&#x2715;</button>
      </div>
    }
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="M-Pesa payments">
      <div class="flex items-stretch">
        <app-records-pager class="min-w-0 flex-1" [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
        @if (total()) { <p class="flex min-h-9 shrink-0 items-center self-stretch border-b border-slate-200 px-3 text-sm text-slate-600">Total <strong class="tabular-nums text-slate-900">{{ totalAmount() | number: '1.2-2' }}</strong></p> }
      </div>
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="M-Pesa payments table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading payments…</p>
        } @else if (items().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="mpesa" class="h-10 w-10 text-slate-400" /><p>No M-Pesa payments for these dates and filters.</p>
          </div>
        } @else {
          <table class="w-full min-w-[1080px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Trx number</th><th scope="col" class="px-3 py-2">Customer</th><th scope="col" class="px-3 py-2">Entry date</th>
                <th scope="col" class="px-3 py-2">Trx date</th><th scope="col" class="px-3 py-2">Trx time</th><th scope="col" class="px-3 py-2">Tel</th><th scope="col" class="px-3 py-2">Account typed</th><th scope="col" class="px-3 py-2">Source</th>
                <th scope="col" class="px-3 py-2 text-right">Amount</th><th scope="col" class="px-3 py-2">Status</th>
                <th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (p of items(); track p.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ p.transactionNumber }}</td>
                  <td class="max-w-56 truncate px-3 py-2" [title]="p.customerName ?? ''">{{ p.customerName || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ p.entryDate ? (p.entryDate | date: 'dd MMM yyyy') : '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ p.transactionDate?.trim() || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ p.transactionTime || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ p.tel || '-' }}</td>
                  <td class="max-w-32 truncate px-3 py-2" [title]="p.billRef ?? ''">{{ p.billRef || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2" [title]="p.fromApi ? 'Received through a payment link or pull' : 'Copied from an M-Pesa SMS'">{{ p.fromApi ? 'API' : 'SMS' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ p.amount === null ? '-' : (p.amount | number: '1.2-2') }}</td>
                  <td class="px-3 py-2"><span class="rounded-full px-2 py-0.5 text-xs" [class]="p.matched ? 'bg-green-50 text-green-700' : 'bg-amber-50 text-amber-800'">{{ p.matched ? 'Matched' : 'Unmatched' }}</span></td>
                  <td class="px-3 py-1 text-right">
                    @if (canMatch() && !p.matched) {
                      <button type="button" class="row-action text-blue-700" title="Match and post billing payment" [attr.aria-label]="'Match receipt ' + p.transactionNumber" (click)="askMatch(p)"><app-icon name="customers" class="h-4 w-4" /></button>
                    }
                    @if (canDelete() && !p.matched) {
                      <button type="button" class="row-action text-red-700" title="Delete" [attr.aria-label]="'Delete payment ' + p.transactionNumber" (click)="askDelete(p)"><app-icon name="delete" class="h-4 w-4" /></button>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-mpesa-delete-dialog [open]="deleteOpen()" [payment]="selected()" (deleted)="onDeleted($event)" (closed)="deleteOpen.set(false)" />
    <app-mpesa-bulk-match-dialog [open]="bulkOpen()" [filter]="currentFilter()" (closed)="onBulkClosed($event)" />
    <app-mpesa-match-dialog [open]="matchOpen()" [payment]="selected()" (saved)="onMatched($event)" (closed)="matchOpen.set(false)" />
    <app-regular-payment-dialog [open]="paymentOpen()" [paymentId]="paymentId()" [justSaved]="true" (changed)="reload()" (closed)="paymentOpen.set(false)" />
  `
})
export class MpesaPaymentsComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly mpesa = inject(MpesaService);
  private readonly dialogs = inject(DialogService);
  readonly canDelete = computed(() => this.auth.can('mpesa.delete'));
  readonly canMatch = computed(() => this.auth.can('mpesa.read') && this.auth.can('billing.read') && this.auth.can('billing.payments'));
  readonly from = signal(monthAgo());
  readonly today = localDay();
  readonly to = signal(localDay());
  readonly search = signal('');
  readonly unmatched = signal(true);
  readonly items = signal<MpesaPayment[]>([]);
  readonly total = signal<number | null>(null);
  readonly totalAmount = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly exporting = signal(false);
  readonly exportError = signal('');
  /** Owner, 27 Dec 2026: after a manual match, where the receipt SMS is going or why it is not sent. */
  readonly receiptNotice = signal<{ sending: boolean; text: string } | null>(null);
  readonly deleteOpen = signal(false);
  readonly matchOpen = signal(false);
  readonly bulkOpen = signal(false);
  readonly currentFilter = computed<PaymentFilter>(() => ({ from: this.from(), to: this.to(), search: this.search(), unmatched: true }));
  readonly paymentOpen = signal(false);
  readonly paymentId = signal<number | null>(null);
  readonly selected = signal<MpesaPayment | null>(null);
  private request = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  private filter(): PaymentFilter { return { from: this.from(), to: this.to(), search: this.search(), unmatched: this.unmatched() }; }

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); }

  setFrom(v: string): void { this.from.set(v); if (v && this.to() && v > this.to()) this.to.set(v); void this.reload(); }
  setTo(v: string): void { this.to.set(v); if (v && this.from() && v < this.from()) this.from.set(v); void this.reload(); }
  setUnmatched(v: boolean): void { this.unmatched.set(v); void this.reload(); }
  onSearch(v: string): void { this.search.set(v); clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => void this.reload(), 300); }

  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set(''); this.exportError.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.mpesa.payments(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total); this.totalAmount.set(page.totalAmount);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'M-Pesa payments could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  async export(): Promise<void> {
    if (this.exporting()) return;
    this.exporting.set(true); this.exportError.set('');
    try {
      const blob = await this.mpesa.exportPayments(this.filter());
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url; a.download = `MpesaPayments-${this.from() || 'all'}-${this.to() || 'all'}.xlsx`;
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (error) {
      this.exportError.set(error instanceof ApiError ? (error.detail || error.message) : 'The Excel file could not be created.');
    } finally { this.exporting.set(false); }
  }

  askDelete(p: MpesaPayment): void { this.selected.set(p); this.deleteOpen.set(true); }
  onBulkClosed(changed: boolean): void { this.bulkOpen.set(false); if (changed) void this.reload(); }
  askMatch(p: MpesaPayment): void { this.receiptNotice.set(null); this.selected.set(p); this.matchOpen.set(true); }
  onMatched(p: RegularPayment): void {
    const r = p.receipt;
    this.receiptNotice.set(!r ? null : r.sending
      ? { sending: true, text: `Sending payment receipt to ${r.phone ?? 'the customer'}.` }
      : { sending: false, text: `Payment receipt not sent: ${r.reason ?? 'unknown reason'}` });
    this.matchOpen.set(false); this.paymentId.set(p.id); this.paymentOpen.set(true); void this.reload();
  }
  onDeleted(p: MpesaPayment): void {
    this.items.set(this.items().filter(x => x.id !== p.id));
    this.total.set(Math.max(0, (this.total() ?? 1) - 1));
    this.totalAmount.set(this.totalAmount() - (p.amount ?? 0));
    void this.dialogs.showMessage('Payment deleted', `${p.transactionNumber} moved to the deleted M-Pesa list.`);
  }
}
