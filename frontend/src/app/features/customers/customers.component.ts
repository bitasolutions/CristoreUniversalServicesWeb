import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError, Customer, Estate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { CustomerDialogComponent, PERIODS } from './customer-dialog.component';
import { CustomersService } from './customers.service';

const PAGE = 15;

/**
 * Port of desktop CustomerList: filter (name, M-Pesa name, phones; plus account and house code), New, View/double-click. Server-side paging.
 * Owner changes (19 Dec 2026): estate filter, then house no. filter; Active by default; sorted by estate, house no., house code;
 * account column hidden, account date shown; icon row actions.
 */
@Component({
  selector: 'app-customers', imports: [DatePipe, DecimalPipe, IconComponent, RecordsPagerComponent, CustomerDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="customers" class="h-6 w-6 text-blue-700" />Customers</h1>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search customers</span>
          <input type="search" placeholder="Name, M-Pesa name, phone, account or house code" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
        </label>
        <label class="w-48"><span class="sr-only">Estate</span>
          <select (change)="onEstate($any($event.target).value)" [disabled]="estatesLoading()">
            <option value="" [selected]="estateId() === null">{{ estatesLoading() ? 'Loading estates…' : 'All estates' }}</option>
            @for (e of estates(); track e.id) { <option [value]="e.id" [selected]="estateId() === e.id">{{ e.code }} - {{ e.name }}</option> }
          </select>
        </label>
        <label class="w-36"><span class="sr-only">House no.</span>
          <input type="search" [placeholder]="estateId() === null ? 'Pick an estate first' : 'House no.'" [value]="houseNo()" [disabled]="estateId() === null"
            [attr.title]="estateId() === null ? 'Choose an estate to filter by house no.' : null" (input)="onHouseNo($any($event.target).value)" maxlength="45" autocomplete="off" />
        </label>
        <label class="w-32"><span class="sr-only">Status</span>
          <select [value]="status()" (change)="onStatus($any($event.target).value)">
            <option value="Active">Active</option><option value="InActive">InActive</option><option value="">All statuses</option>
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
            @if (filtered()) { <p>No customers match the current search, estate, house no. or status. Clear or change them.</p> }
            @else { <p>No customers yet.@if (canWrite()) { Use <strong>New customer</strong> to add one.}</p> }
          </div>
        } @else {
          <table class="w-full min-w-[900px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Tel</th>
                <th scope="col" class="px-3 py-2">Estate</th><th scope="col" class="px-3 py-2">House no.</th><th scope="col" class="px-3 py-2">House code</th>
                <th scope="col" class="px-3 py-2">Account date</th><th scope="col" class="px-3 py-2">Period</th><th scope="col" class="px-3 py-2">Status</th>
                <th scope="col" class="px-3 py-2 text-right">Charges</th><th scope="col" class="px-3 py-2 text-right">Opening bal.</th>
                <th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (c of items(); track c.id) {
                <!-- Owner rule: customers with no charges (0) are highlighted. -->
                <tr class="border-t border-slate-100" [class]="c.charges === 0 ? 'bg-amber-50 hover:bg-amber-100' : 'hover:bg-blue-50/60'"
                  [attr.title]="c.charges === 0 ? 'No charges set' : null" (dblclick)="openCustomer(c)">
                  <td class="max-w-56 truncate px-3 py-2 font-semibold" [title]="c.name">{{ c.name }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ c.contact1 || '-' }}</td>
                  <td class="max-w-40 truncate px-3 py-2" [title]="c.estateName ?? ''">{{ c.estateName || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ c.houseNo || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ c.houseCode || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ c.accountDate | date: 'dd MMM yyyy' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ period(c.paymentPeriod) }}</td>
                  <td class="px-3 py-2"><span class="rounded-full px-2 py-0.5 text-xs" [class]="c.status === 'Active' ? 'bg-green-50 text-green-700' : 'bg-slate-100 text-slate-600'">{{ c.status }}</span></td>
                  <td class="px-3 py-2 text-right tabular-nums" [class.font-semibold]="c.charges === 0" [class.text-amber-700]="c.charges === 0">{{ c.charges | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ c.currentBalance | number: '1.2-2' }}</td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="openCustomer(c)" [attr.title]="canWrite() ? 'Edit' : 'View'"
                      [attr.aria-label]="(canWrite() ? 'Edit customer ' : 'View customer ') + c.name"><app-icon [name]="canWrite() ? 'edit' : 'view'" class="h-4 w-4" /></button>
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
  readonly status = signal('Active');
  readonly estateId = signal<number | null>(null);
  readonly houseNo = signal('');
  readonly estates = signal<Estate[]>([]);
  readonly estatesLoading = signal(false);
  readonly filtered = computed(() => !!this.search() || this.estateId() !== null || this.status() !== '');
  readonly dialogOpen = signal(false);
  readonly selected = signal<Customer | null>(null);
  private request = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); void this.loadEstates(); }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); }

  private async loadEstates(): Promise<void> {
    this.estatesLoading.set(true);
    // The list still works unfiltered if the options fail to load.
    try { this.estates.set(await this.customers.estateOptions()); } catch { this.estates.set([]); } finally { this.estatesLoading.set(false); }
  }

  period(value: number | null): string { return PERIODS.find(p => p.value === value)?.label ?? '-'; }
  onSearch(value: string): void { this.search.set(value); this.debounce(); }
  onHouseNo(value: string): void { this.houseNo.set(value); this.debounce(); }
  onEstate(value: string): void {
    this.estateId.set(value ? Number(value) : null);
    if (!value) this.houseNo.set(''); // the house no. filter only applies within an estate
    void this.reload();
  }
  onStatus(value: string): void { this.status.set(value); void this.reload(); }
  private debounce(): void { clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => void this.reload(), 300); }

  /** Reset paging and load the first page; stale responses from earlier filters are ignored. */
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.customers.list(this.search(), this.status(), this.estateId(), this.houseNo(), skip, PAGE);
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
