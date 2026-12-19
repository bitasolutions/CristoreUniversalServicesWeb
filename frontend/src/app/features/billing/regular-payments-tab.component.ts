import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { isoDate, monthAgo } from '../accounts/accounts.service';
import { BillingService, RegularPayment, RegularPaymentFilter } from './billing.service';
import { ReceiveRegularPaymentDialogComponent } from './receive-regular-payment-dialog.component';
import { RegularPaymentDialogComponent } from './regular-payment-dialog.component';

const PAGE = 15;

/** M13 regular-customer payments: filters, total received, Receive payment, and each payment with what it updated. */
@Component({
  selector: 'app-regular-payments-tab',
  imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent, ReceiveRegularPaymentDialogComponent, RegularPaymentDialogComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-36 text-xs">From<input class="mt-0.5" type="date" [value]="filter().from" [max]="filter().to || today" (change)="set({ from: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">To<input class="mt-0.5" type="date" [value]="filter().to" [min]="filter().from" [max]="today" (change)="set({ to: $any($event.target).value })" /></label>
      <label class="min-w-40 flex-1 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Receipt no, account, name, M-Pesa code" [value]="filter().search" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" />
      </label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
      @if (canReceive()) { <button type="button" class="primary" (click)="receiveOpen.set(true)">Receive payment</button> }
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Regular payments list">
      <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
        <span>Received: <strong class="tabular-nums">{{ totalAmount() | number: '1.2-2' }}</strong> <span class="text-xs text-slate-500">(reversed payments not counted)</span></span>
      </div>
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Regular payments table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading payments…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">No payments recorded from the web for these filters.</p>
        } @else {
          <table class="w-full min-w-[900px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="w-28 px-3 py-2">No.</th><th scope="col" class="w-28 px-3 py-2">Date</th><th scope="col" class="px-3 py-2">Customer</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Amount</th><th scope="col" class="w-28 px-3 py-2">Mode</th><th scope="col" class="w-36 px-3 py-2">Into</th>
                <th scope="col" class="w-32 px-3 py-2">Reference</th><th scope="col" class="w-24 px-3 py-2">Status</th>
                <th scope="col" class="w-12 px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (p of items(); track p.id) {
                <tr class="cursor-pointer border-t border-slate-100 hover:bg-blue-50/60" [class.text-slate-400]="p.reversed" (click)="view(p.id, false)">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ p.number }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ p.date | date: 'dd MMM yyyy' }}</td>
                  <td class="max-w-0 truncate px-3 py-2" [title]="p.name + ' · ' + p.account">{{ p.name }} <span class="text-slate-500">· {{ p.account }}</span></td>
                  <td class="px-3 py-2 text-right tabular-nums" [class.line-through]="p.reversed">{{ p.amount | number: '1.2-2' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ p.mode }}</td>
                  <td class="max-w-0 truncate px-3 py-2">{{ p.accountName }}</td>
                  <td class="max-w-0 truncate px-3 py-2">{{ p.reference || '-' }}</td>
                  <td class="px-3 py-2">@if (p.reversed) { <span class="rounded bg-red-50 px-1.5 py-0.5 text-xs text-red-800">Reversed</span> } @else { <span class="rounded bg-green-50 px-1.5 py-0.5 text-xs text-green-800">Received</span> }</td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="$event.stopPropagation(); view(p.id, false)" title="View" [attr.aria-label]="'View payment ' + p.number"><app-icon name="view" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-receive-regular-payment-dialog [open]="receiveOpen()" (saved)="received($event)" (closed)="receiveOpen.set(false)" />
    <app-regular-payment-dialog [open]="paymentOpen()" [paymentId]="paymentId()" [justSaved]="justSaved()" (changed)="reload()" (closed)="paymentOpen.set(false)" />
  `
})
export class RegularPaymentsTabComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly billing = inject(BillingService);
  readonly today = isoDate();
  readonly canReceive = computed(() => this.auth.can('billing.payments'));
  readonly filter = signal<RegularPaymentFilter>({ search: '', from: monthAgo(), to: isoDate() });
  readonly items = signal<RegularPayment[]>([]);
  readonly total = signal<number | null>(null);
  readonly totalAmount = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly receiveOpen = signal(false);
  readonly paymentOpen = signal(false);
  readonly paymentId = signal<number | null>(null);
  readonly justSaved = signal(false);
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.timer); }
  set(change: Partial<RegularPaymentFilter>): void { this.filter.update(f => ({ ...f, ...change })); void this.reload(); }
  onSearch(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.set({ search: value }), 300); }
  view(id: number, justSaved: boolean): void { this.paymentId.set(id); this.justSaved.set(justSaved); this.paymentOpen.set(true); }
  received(p: RegularPayment): void { void this.reload(); this.view(p.id, true); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.billing.payments(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total); this.totalAmount.set(page.totalAmount);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Payments could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
