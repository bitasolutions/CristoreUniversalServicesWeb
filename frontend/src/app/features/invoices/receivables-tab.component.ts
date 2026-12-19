import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { InvoicesService, Receipt, Receivable } from './invoices.service';
import { ReceiptDialogComponent } from './receipt-dialog.component';
import { PaymentCustomer, ReceivePaymentDialogComponent } from './receive-payment-dialog.component';

const PAGE = 15;

/** M12 receivables (owner: invoices only): credit customers' unpaid invoice balances, largest first, with Receive. */
@Component({
  selector: 'app-invoice-receivables-tab', imports: [DatePipe, DecimalPipe, RecordsPagerComponent, ReceivePaymentDialogComponent, ReceiptDialogComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-72 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Name, account, house, phone" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" />
      </label>
      <button type="button" class="secondary ml-auto" [disabled]="loading()" (click)="reload()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Receivables">
      <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
        <span>Customers: <strong class="tabular-nums">{{ total() ?? '-' }}</strong></span>
        <span>Owed on invoices: <strong class="tabular-nums">{{ totalBalance() | number: '1.2-2' }}</strong></span>
        <span>Overdue: <strong class="tabular-nums" [class.text-red-700]="totalOverdue() > 0">{{ totalOverdue() | number: '1.2-2' }}</strong></span>
      </div>
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Receivables table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">No customer owes anything on invoices.</p>
        } @else {
          <table class="w-full min-w-[900px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Customer</th><th scope="col" class="px-3 py-2">Phone</th>
                <th scope="col" class="px-3 py-2">Estate · house</th><th scope="col" class="w-20 px-3 py-2 text-right">Invoices</th><th scope="col" class="w-28 px-3 py-2">Oldest</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Owes</th><th scope="col" class="w-28 px-3 py-2 text-right">Overdue</th>
                @if (canReceive()) { <th scope="col" class="w-24 px-3 py-2"><span class="sr-only">Actions</span></th> }</tr>
            </thead>
            <tbody>
              @for (r of items(); track r.customerId) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ r.account }}</td>
                  <td class="max-w-56 truncate px-3 py-2" [title]="r.name">{{ r.name }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ r.contact || '-' }}</td>
                  <td class="max-w-48 truncate px-3 py-2">{{ place(r) }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ r.invoices }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ r.oldestDate | date: 'dd MMM yyyy' }}</td>
                  <td class="px-3 py-2 text-right font-semibold tabular-nums">{{ r.balance | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums" [class.text-red-700]="r.overdue > 0">{{ r.overdue ? (r.overdue | number: '1.2-2') : '-' }}</td>
                  @if (canReceive()) {
                    <td class="px-3 py-1 text-right"><button type="button" class="secondary !px-2 !py-1 text-xs" (click)="receive(r)" [attr.aria-label]="'Receive payment from ' + r.name">Receive</button></td>
                  }
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-receive-payment-dialog [open]="receiveOpen()" [preset]="preset()" (saved)="received($event)" (closed)="receiveOpen.set(false)" />
    <app-receipt-dialog [open]="receiptOpen()" [receiptId]="receiptId()" [justSaved]="true" (changed)="reload()" (closed)="receiptOpen.set(false)" />
  `
})
export class InvoiceReceivablesTabComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly invoices = inject(InvoicesService);
  readonly canReceive = computed(() => this.auth.can('payments.receive'));
  readonly items = signal<Receivable[]>([]);
  readonly total = signal<number | null>(null);
  readonly totalBalance = signal(0);
  readonly totalOverdue = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly receiveOpen = signal(false);
  readonly preset = signal<PaymentCustomer | null>(null);
  readonly receiptOpen = signal(false);
  readonly receiptId = signal<number | null>(null);
  private search = '';
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  place(r: Receivable): string { return [r.estateName, r.houseNo].filter(x => !!x && x.trim()).join(' · ') || '-'; }
  onSearch(value: string): void { this.search = value; clearTimeout(this.timer); this.timer = setTimeout(() => void this.reload(), 300); }
  receive(r: Receivable): void { this.preset.set({ id: r.customerId, name: r.name, account: r.account }); this.receiveOpen.set(true); }
  received(r: Receipt): void { void this.reload(); this.receiptId.set(r.id); this.receiptOpen.set(true); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.invoices.receivables(this.search, skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.customerId === i.customerId))]);
      this.total.set(page.total); this.totalBalance.set(page.totalBalance); this.totalOverdue.set(page.totalOverdue);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Receivables could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
