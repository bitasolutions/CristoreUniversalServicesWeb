import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { AccountsService, Expense, ExpenseFilter, isoDate, NamedItem, Supplier } from './accounts.service';
import { ExpenseDialogComponent } from './expense-dialog.component';
import { PayDialogComponent } from './pay-dialog.component';

const PAGE = 15;
export const STATUS_CLASS: Record<string, string> = {
  'Paid': 'bg-green-50 text-green-800', 'Unpaid': 'bg-amber-50 text-amber-800', 'Part paid': 'bg-blue-50 text-blue-800', 'Overdue': 'bg-red-50 text-red-800'
};

/** M11 expenses list (desktop ExpensesList) with filters, totals, New expense, Edit and Pay. */
@Component({
  selector: 'app-expenses-tab', imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent, ExpenseDialogComponent, PayDialogComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-36 text-xs">From<input class="mt-0.5" type="date" [value]="filter().from" [max]="filter().to || today" (change)="set({ from: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">To<input class="mt-0.5" type="date" [value]="filter().to" [min]="filter().from" [max]="today" (change)="set({ to: $any($event.target).value })" /></label>
      <label class="w-44 text-xs">Type
        <select class="mt-0.5" (change)="set({ typeId: num($any($event.target).value) })">
          <option value="">All types</option>@for (t of types(); track t.id) { <option [value]="t.id" [selected]="filter().typeId === t.id">{{ t.name }}</option> }
        </select>
      </label>
      <label class="w-44 text-xs">Supplier
        <select class="mt-0.5" (change)="set({ supplierId: num($any($event.target).value) })">
          <option value="">All suppliers</option>@for (s of suppliers(); track s.id) { <option [value]="s.id" [selected]="filter().supplierId === s.id">{{ s.name }}</option> }
        </select>
      </label>
      <label class="w-32 text-xs">Status
        <select class="mt-0.5" (change)="set({ status: $any($event.target).value })">
          <option value="all">All</option><option value="paid">Paid</option><option value="unpaid">Unpaid bills</option>
        </select>
      </label>
      <label class="min-w-40 flex-1 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Memo, type, supplier, reference" [value]="filter().search" maxlength="100" autocomplete="off"
          (input)="onSearch($any($event.target).value)" />
      </label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
      @if (canWrite()) { <button type="button" class="primary" (click)="edit(null)">New expense</button> }
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Expenses list">
      <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
        <span>Total spent: <strong class="tabular-nums">{{ totalAmount() | number: '1.2-2' }}</strong></span>
        <span>Unpaid bills: <strong class="tabular-nums" [class.text-red-700]="totalBalance() > 0">{{ totalBalance() | number: '1.2-2' }}</strong></span>
      </div>
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Expenses table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading expenses…</p>
        } @else if (items().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="charges" class="h-10 w-10 text-slate-400" />
            <p>No expenses for these filters.@if (canWrite()) { Use <strong>New expense</strong> to add one.}</p>
          </div>
        } @else {
          <table class="w-full min-w-[900px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Date</th><th scope="col" class="px-3 py-2">Type</th><th scope="col" class="px-3 py-2">Supplier</th>
                <th scope="col" class="px-3 py-2">Memo</th><th scope="col" class="px-3 py-2 text-right">Amount</th><th scope="col" class="px-3 py-2 text-right">Balance</th>
                <th scope="col" class="px-3 py-2">Status</th><th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (e of items(); track e.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60" (dblclick)="edit(e)">
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ e.date | date: 'dd MMM yyyy' }}</td>
                  <td class="max-w-40 truncate px-3 py-2" [title]="e.typeName || ''">{{ e.typeName || '-' }}</td>
                  <td class="max-w-40 truncate px-3 py-2" [title]="e.supplierName || ''">{{ e.supplierName || '-' }}</td>
                  <td class="max-w-0 truncate px-3 py-2 text-slate-600" [title]="e.memo || ''">{{ e.memo || '-' }}@if (e.paymentMode) { <span class="text-xs text-slate-400"> · {{ e.paymentMode }}</span> }</td>
                  <td class="whitespace-nowrap px-3 py-2 text-right tabular-nums">{{ e.amount | number: '1.2-2' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 text-right tabular-nums">{{ e.balance ? (e.balance | number: '1.2-2') : '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2"><span class="rounded px-1.5 py-0.5 text-xs font-semibold" [class]="statusClass[e.status]">{{ e.status }}</span>
                    @if (e.dueDate && e.balance) { <span class="block text-xs text-slate-500">due {{ e.dueDate | date: 'dd MMM' }}</span> }</td>
                  <td class="whitespace-nowrap px-3 py-1 text-right">
                    @if (canPay() && e.balance > 0) { <button type="button" class="mr-1 rounded border border-green-600 px-2 py-0.5 text-xs font-semibold text-green-700 hover:bg-green-50" (click)="pay(e)">Pay</button> }
                    <button type="button" class="row-action" (click)="edit(e)" [attr.title]="editable(e) ? 'Edit' : 'View'" [attr.aria-label]="(editable(e) ? 'Edit' : 'View') + ' expense ' + e.id">
                      <app-icon [name]="editable(e) ? 'edit' : 'view'" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-expense-dialog [open]="dialogOpen()" [expense]="selected()" [types]="types()" [suppliers]="suppliers()" [canWrite]="canWrite()"
      (saved)="onSaved()" (closed)="dialogOpen.set(false)" />
    <app-pay-dialog [open]="payOpen()" [expense]="selected()" (saved)="onSaved()" (closed)="payOpen.set(false)" />
  `
})
export class ExpensesTabComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly accounts = inject(AccountsService);
  readonly statusClass = STATUS_CLASS;
  readonly today = isoDate();
  readonly canWrite = computed(() => this.auth.can('expenses.write'));
  readonly canPay = computed(() => this.auth.can('expenses.pay'));
  readonly types = signal<NamedItem[]>([]);
  readonly suppliers = signal<Supplier[]>([]);
  readonly filter = signal<ExpenseFilter>({ from: isoDate(new Date(new Date().getFullYear(), new Date().getMonth(), 1)), to: isoDate(), typeId: null, supplierId: null, status: 'all', search: '' });
  readonly items = signal<Expense[]>([]);
  readonly total = signal<number | null>(null);
  readonly totalAmount = signal(0);
  readonly totalBalance = signal(0);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly dialogOpen = signal(false);
  readonly payOpen = signal(false);
  readonly selected = signal<Expense | null>(null);
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.lists(); void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  /** Paid expenses open view-only. */
  editable(e: Expense): boolean { return this.canWrite() && e.status !== 'Paid'; }
  num(v: string): number | null { return v ? Number(v) : null; }
  set(change: Partial<ExpenseFilter>): void { this.filter.update(f => ({ ...f, ...change })); void this.reload(); }
  onSearch(value: string): void { this.filter.update(f => ({ ...f, search: value })); clearTimeout(this.timer); this.timer = setTimeout(() => void this.reload(), 300); }

  private async lists(): Promise<void> {
    try { const [t, s] = await Promise.all([this.accounts.expenseTypes(), this.accounts.suppliers()]); this.types.set(t); this.suppliers.set(s); }
    catch { /* the filters stay empty; the list itself reports errors */ }
  }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.accounts.expenses(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total); this.totalAmount.set(page.totalAmount); this.totalBalance.set(page.totalBalance);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Expenses could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  async edit(e: Expense | null): Promise<void> {
    // Open with the payment history (the list rows carry no payments).
    if (e && e.payLater) { try { e = await this.accounts.expense(e.id); } catch { /* fall back to the list row */ } }
    if (this.suppliers().length === 0 || this.types().length === 0) await this.lists();
    this.selected.set(e); this.dialogOpen.set(true);
  }
  pay(e: Expense): void { this.selected.set(e); this.payOpen.set(true); }
  onSaved(): void { void this.lists(); void this.reload(); }
}
