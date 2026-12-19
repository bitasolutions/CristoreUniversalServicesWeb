import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { AccountsService, Expense, Payables } from './accounts.service';
import { STATUS_CLASS } from './expenses-tab.component';
import { PayDialogComponent } from './pay-dialog.component';

const PAGE = 15;

/** M11 accounts payable: unpaid bills by supplier (oldest due first), with Pay. */
@Component({
  selector: 'app-payables-tab', imports: [DatePipe, DecimalPipe, RecordsPagerComponent, PayDialogComponent], host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-center gap-3 px-4 pb-3">
      <div class="rounded-md border border-slate-300 bg-white px-4 py-2"><p class="text-xs text-slate-500">You owe</p><p class="text-lg font-semibold tabular-nums">{{ (data()?.total ?? 0) | number: '1.2-2' }}</p></div>
      <div class="rounded-md border border-red-200 bg-red-50 px-4 py-2"><p class="text-xs text-red-700">Overdue</p><p class="text-lg font-semibold tabular-nums text-red-800">{{ (data()?.overdue ?? 0) | number: '1.2-2' }}</p></div>
      <label class="ml-auto w-56 text-xs">Supplier
        <select class="mt-0.5" (change)="supplier.set($any($event.target).value); shown.set(PAGE)">
          <option value="">All suppliers</option>@for (s of data()?.suppliers ?? []; track s.supplierName) { <option [value]="s.supplierName">{{ s.supplierName }} ({{ s.balance | number: '1.0-0' }})</option> }
        </select>
      </label>
      <button type="button" class="secondary self-end" [disabled]="loading()" (click)="load()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Unpaid bills">
      <app-records-pager [loaded]="visible().length" [total]="loading() || error() ? null : bills().length" [hasMore]="visible().length < bills().length" (more)="shown.set(shown() + PAGE)" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Unpaid bills table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="load()">Try again</button></div>
        } @else if (loading() && !data()) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading payables…</p>
        } @else if (bills().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">Nothing owed. Bills saved as <strong>Pay later</strong> appear here until they are paid.</p>
        } @else {
          <table class="w-full min-w-[820px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="px-3 py-2">Supplier</th><th scope="col" class="px-3 py-2">Type</th><th scope="col" class="px-3 py-2">Date</th>
                <th scope="col" class="px-3 py-2">Due</th><th scope="col" class="px-3 py-2 text-right">Bill</th><th scope="col" class="px-3 py-2 text-right">Paid</th>
                <th scope="col" class="px-3 py-2 text-right">Balance</th><th scope="col" class="px-3 py-2">Status</th><th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th></tr>
            </thead>
            <tbody>
              @for (b of visible(); track b.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60">
                  <td class="max-w-48 truncate px-3 py-2 font-semibold" [title]="b.supplierName || ''">{{ b.supplierName || '-' }}</td>
                  <td class="max-w-40 truncate px-3 py-2" [title]="(b.typeName || '') + (b.memo ? ' · ' + b.memo : '')">{{ b.typeName || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ b.date | date: 'dd MMM yyyy' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ b.dueDate ? (b.dueDate | date: 'dd MMM yyyy') : '-' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.amount | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.paid | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right font-semibold tabular-nums">{{ b.balance | number: '1.2-2' }}</td>
                  <td class="px-3 py-2"><span class="rounded px-1.5 py-0.5 text-xs font-semibold" [class]="statusClass[b.status]">{{ b.status }}</span></td>
                  <td class="px-3 py-1 text-right">@if (canPay()) { <button type="button" class="rounded border border-green-600 px-2 py-0.5 text-xs font-semibold text-green-700 hover:bg-green-50" (click)="pay(b)">Pay</button> }</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-pay-dialog [open]="payOpen()" [expense]="selected()" (saved)="load()" (closed)="payOpen.set(false)" />
  `
})
export class PayablesTabComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly accounts = inject(AccountsService);
  readonly statusClass = STATUS_CLASS;
  readonly canPay = computed(() => this.auth.can('expenses.pay'));
  readonly data = signal<Payables | null>(null);
  readonly supplier = signal('');
  readonly bills = computed(() => (this.data()?.bills ?? []).filter(b => !this.supplier() || (b.supplierName || 'No supplier') === this.supplier()));
  readonly PAGE = PAGE;
  readonly shown = signal(PAGE);
  readonly visible = computed(() => this.bills().slice(0, this.shown()));
  readonly loading = signal(false);
  readonly error = signal('');
  readonly payOpen = signal(false);
  readonly selected = signal<Expense | null>(null);

  ngOnInit(): void { void this.load(); }
  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try { this.data.set(await this.accounts.payables()); this.shown.set(PAGE); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'Payables could not be loaded.'); }
    finally { this.loading.set(false); }
  }
  pay(b: Expense): void { this.selected.set(b); this.payOpen.set(true); }
}
