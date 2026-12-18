import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError, Customer } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { CustomerDialogComponent, PERIODS } from './customer-dialog.component';
import { CustomersService } from './customers.service';

const PAGE = 15;

/** Port of desktop CustomerList: filter (name, M-Pesa name, phones; plus account and house code), New, View/double-click. Server-side paging. */
@Component({
  selector: 'app-customers', imports: [DecimalPipe, IconComponent, RecordsPagerComponent, CustomerDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="customers" class="h-6 w-6 text-blue-700" />Customers</h1>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        <label class="min-w-44 max-w-80 flex-1"><span class="sr-only">Search customers</span>
          <input type="search" placeholder="Name, M-Pesa name, phone, account or house code" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
        </label>
        <label class="w-36"><span class="sr-only">Status</span>
          <select [value]="status()" (change)="onStatus($any($event.target).value)">
            <option value="">All statuses</option><option value="Active">Active</option><option value="InActive">InActive</option>
          </select>
        </label>
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
        @if (canWrite()) { <button type="button" class="primary" (click)="openNew()">New customer</button> }
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Customers list">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Customers table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading customers…</p>
        } @else if (items().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="customers" class="h-10 w-10 text-slate-400" />
            @if (search() || status()) { <p>No customers match the current search or status. Clear or change them.</p> }
            @else { <p>No customers yet.@if (canWrite()) { Use <strong>New customer</strong> to add one.}</p> }
          </div>
        } @else {
          <table class="w-full min-w-[980px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">M-Pesa name</th>
                <th scope="col" class="px-3 py-2">Tel</th><th scope="col" class="px-3 py-2">Estate</th><th scope="col" class="px-3 py-2">House code</th>
                <th scope="col" class="px-3 py-2">House no.</th><th scope="col" class="px-3 py-2">Period</th><th scope="col" class="px-3 py-2">Status</th>
                <th scope="col" class="px-3 py-2 text-right">Charges</th><th scope="col" class="px-3 py-2 text-right">Opening bal.</th>
                <th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (c of items(); track c.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60" (dblclick)="openCustomer(c)">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ c.account }}</td>
                  <td class="max-w-56 truncate px-3 py-2" [title]="c.name">{{ c.name }}</td>
                  <td class="max-w-44 truncate px-3 py-2 text-slate-600" [title]="c.mpesaName ?? ''">{{ c.mpesaName || '—' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ c.contact1 }}</td>
                  <td class="max-w-40 truncate px-3 py-2" [title]="c.estateName ?? ''">{{ c.estateName || '—' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ c.houseCode || '—' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ c.houseNo || '—' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ period(c.paymentPeriod) }}</td>
                  <td class="px-3 py-2"><span class="rounded-full px-2 py-0.5 text-xs" [class]="c.status === 'Active' ? 'bg-green-50 text-green-700' : 'bg-slate-100 text-slate-600'">{{ c.status }}</span></td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ c.charges | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ c.currentBalance | number: '1.2-2' }}</td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="rounded border border-slate-300 px-2 py-0.5 text-xs font-semibold text-slate-700 hover:bg-white" (click)="openCustomer(c)"
                      [attr.aria-label]="(canWrite() ? 'Edit customer ' : 'View customer ') + c.account">{{ canWrite() ? 'Edit' : 'View' }}</button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-customer-dialog [open]="dialogOpen()" [customer]="selected()" [canWrite]="canWrite()" (saved)="onSaved($event)" (closed)="dialogOpen.set(false)" />
  `
})
export class CustomersComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly customers = inject(CustomersService);
  readonly canWrite = computed(() => this.auth.can('customers.write'));
  readonly items = signal<Customer[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly search = signal('');
  readonly status = signal('');
  readonly dialogOpen = signal(false);
  readonly selected = signal<Customer | null>(null);
  private request = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); }

  period(value: number | null): string { return PERIODS.find(p => p.value === value)?.label ?? '—'; }
  onSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => void this.reload(), 300);
  }
  onStatus(value: string): void { this.status.set(value); void this.reload(); }

  /** Reset paging and load the first page; stale responses from earlier filters are ignored. */
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.customers.list(this.search(), this.status(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Customers could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  openNew(): void { this.selected.set(null); this.dialogOpen.set(true); }
  openCustomer(customer: Customer): void { this.selected.set(customer); this.dialogOpen.set(true); }
  onSaved(customer: Customer): void {
    // Show the server-confirmed row at once; a refresh would reset the user's place in the paged list.
    const exists = this.items().some(c => c.id === customer.id);
    this.items.set(exists ? this.items().map(c => c.id === customer.id ? customer : c) : [customer, ...this.items()]);
    if (!exists) this.total.set((this.total() ?? 0) + 1);
  }
}
