import { DatePipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ColumnDirective, ColumnsDirective, GridComponent, GroupService, GroupSettingsModel, RecordDoubleClickEventArgs, ReorderService, ResizeService, RowDataBoundEventArgs, SortEventArgs, SortService } from '@syncfusion/ej2-angular-grids';
import { ApiError, Customer, Estate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { ImportDialogComponent } from '../../shared/import-dialog.component';
import { BillingService } from '../billing/billing.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { CustomerDialogComponent, PERIODS, PICKUP_DAYS } from './customer-dialog.component';
import { CustomerStatementDialogComponent } from '../billing/customer-statement-dialog.component';
import { CustomersService } from './customers.service';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { PhoneIssuesDialogComponent } from './phone-issues-dialog.component';

const PAGE = 15;

/**
 * Port of desktop CustomerList: filter (name, M-Pesa name, phones; plus account and house code), New, View/double-click. Server-side paging.
 * Owner changes (19 Dec 2026): estate filter, then house no. filter; Active by default; sorted by estate, house no., house code;
 * account column hidden, account date shown; icon row actions.
 */
@Component({
  selector: 'app-customers', imports: [DatePipe, IconComponent, RecordsPagerComponent, CustomerDialogComponent, EstatePickerComponent, CustomerStatementDialogComponent, PhoneIssuesDialogComponent, ImportDialogComponent, GridComponent, ColumnsDirective, ColumnDirective], providers: [SortService, ReorderService, ResizeService, GroupService], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="customers" class="h-6 w-6 text-blue-700" />Customers</h1>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search customers</span>
          <input type="search" placeholder="Name, M-Pesa name, phone, account or house code" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
        </label>
        <app-estate-picker class="w-64" [estates]="estates()" [value]="estateId()" [loading]="estatesLoading()" allLabel="All estates" (picked)="onEstate($event)" />
        <label class="w-36"><span class="sr-only">House no.</span>
          <input type="search" [placeholder]="estateId() === null ? 'Pick an estate first' : 'House no.'" [value]="houseNo()" [disabled]="estateId() === null"
            [attr.title]="estateId() === null ? 'Choose an estate to filter by house no.' : null" (input)="onHouseNo($any($event.target).value)" maxlength="45" autocomplete="off" />
        </label>
        <label class="w-32"><span class="sr-only">Status</span>
          <select [value]="status()" (change)="onStatus($any($event.target).value)">
            <option value="Active">Active</option><option value="InActive">InActive</option><option value="">All statuses</option>
          </select>
        </label>
        <label class="w-32"><span class="sr-only">Pickup day</span>
          <select [value]="pickupDay()" (change)="onPickupDay($any($event.target).value)">
            <option value="">All days</option>@for (d of pickupDays; track d) { <option [value]="d">{{ d }}</option> }<option value="none">Not set</option>
          </select>
        </label>
        <label class="flex items-center gap-2 whitespace-nowrap text-sm"><input type="checkbox" [checked]="grouped()" (change)="groupEstate($any($event.target).checked)" />Group by estate</label>
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
        @if (canWrite()) { <button type="button" class="secondary" (click)="phoneIssuesOpen.set(true)">Phone numbers to fix</button> }
        @if (canWrite()) { <button type="button" class="secondary" (click)="importOpen.set(true)">Import from Excel</button> }
        @if (canWrite()) { <button type="button" class="primary" (click)="openNew()">New customer</button> }
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Customers list">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      @if (notice()) { <p class="shrink-0 border-b border-green-200 bg-green-50 px-3 py-2 text-sm text-green-900" role="status">{{ notice() }}</p> }
      @if (error()) {
        <div class="flex shrink-0 items-center gap-3 px-3 py-2 text-sm text-red-800" role="alert">{{ error() }}<button type="button" class="secondary" (click)="reload()">Try again</button></div>
      }
      <p class="shrink-0 px-3 py-1 text-xs text-slate-500">Drag headers to reorder columns; click to sort. Estate groups show loaded records; use More to load the rest.</p>
      <div class="min-h-0 flex-1 overflow-hidden" aria-label="Customers table" [attr.aria-busy]="loading()">
        <ejs-grid class="customers-grid" height="100%" [dataSource]="items()" [allowSorting]="true" [allowMultiSorting]="false"
          [allowReordering]="true" [allowResizing]="true" [allowGrouping]="true" [groupSettings]="groupSettings()"
          [enableStickyHeader]="true" [enableHover]="true" gridLines="Both" rowHeight="32"
          (actionComplete)="sorted($event)" (recordDoubleClick)="doubleClick($event)" (rowDataBound)="rowBound($event)">
          <e-columns>
            <e-column field="id" [isPrimaryKey]="true" [visible]="false" [allowGrouping]="false" [allowSorting]="false"></e-column>
            <e-column field="name" headerText="Name" width="210" clipMode="EllipsisWithTooltip" [allowGrouping]="false"></e-column>
            <e-column field="systemAccountNo" headerText="System acc." width="110" [allowGrouping]="false"><ng-template #template let-c>{{ c.systemAccountNo || '-' }}</ng-template></e-column>
            <e-column field="contact1" headerText="Tel" width="115" [allowGrouping]="false"><ng-template #template let-c>{{ c.contact1 || '-' }}</ng-template></e-column>
            <e-column field="estateName" headerText="Estate" width="160" clipMode="EllipsisWithTooltip"><ng-template #template let-c>{{ c.estateName || '-' }}</ng-template></e-column>
            <e-column field="houseNo" headerText="House no." width="100" [allowGrouping]="false"><ng-template #template let-c>{{ c.houseNo || '-' }}</ng-template></e-column>
            <e-column field="houseCode" headerText="House code" width="110" [allowGrouping]="false"><ng-template #template let-c>{{ c.houseCode || '-' }}</ng-template></e-column>
            <e-column field="accountDate" headerText="Account date" width="135" [allowGrouping]="false"><ng-template #template let-c>{{ c.accountDate | date: 'dd MMM yyyy' }}</ng-template></e-column>
            <e-column field="pickupDay" headerText="Pickup day" width="115" [allowGrouping]="false"><ng-template #template let-c>{{ c.pickupDay || '-' }}</ng-template></e-column>
            <e-column field="paymentPeriod" headerText="Period" width="100" [allowGrouping]="false"><ng-template #template let-c>{{ period(c.paymentPeriod) }}</ng-template></e-column>
            <e-column field="status" headerText="Status" width="100" [allowGrouping]="false"><ng-template #template let-c><span class="rounded-full px-2 py-0.5 text-xs" [class]="c.status === 'Active' ? 'bg-green-50 text-green-700' : 'bg-slate-100 text-slate-600'">{{ c.status }}</span></ng-template></e-column>
            <e-column field="charges" headerText="Charges" width="110" textAlign="Right" format="N2" [allowGrouping]="false"></e-column>
            <e-column field="currentBalance" headerText="Opening bal." width="125" textAlign="Right" format="N2" [allowGrouping]="false"></e-column>
            <e-column headerText="Actions" width="200" [allowGrouping]="false" [allowSorting]="false">
              <ng-template #template let-c>@if (canStatement()) { <button type="button" class="row-action" (click)="statementAccount.set(c.account)" title="Customer statement" [attr.aria-label]="'Customer statement for ' + c.name"><app-icon name="balance" class="h-4 w-4" /></button> }<button type="button" class="row-action" (click)="openCustomer(c)" [attr.title]="canWrite() ? 'Edit' : 'View'" [attr.aria-label]="(canWrite() ? 'Edit customer ' : 'View customer ') + c.name"><app-icon [name]="canWrite() ? 'edit' : 'view'" class="h-4 w-4" /></button>@if (canWrite() && c.status === 'InActive') { <button type="button" class="secondary ml-1 border-emerald-400 bg-emerald-50 px-2 py-0.5 text-xs text-emerald-900 hover:bg-emerald-100" [disabled]="reactivating() !== null" title="Set Active again and add the year rows and bills they missed" [attr.aria-label]="'Reactivate ' + c.name" (click)="reactivate(c)">{{ reactivating() === c.id ? 'Reactivating…' : 'Reactivate' }}</button> }@if (isAdmin()) { <button type="button" class="row-action ml-1 text-red-700" [disabled]="deleting() !== null" title="Delete (only with no payment history)" [attr.aria-label]="'Delete customer ' + c.name" (click)="remove(c)"><app-icon name="delete" class="h-4 w-4" /></button> }</ng-template>
            </e-column>
          </e-columns>
          <ng-template #emptyRecordTemplate><span role="status">{{ loading() ? 'Loading customers…' : error() ? 'Customers could not be loaded. Try again.' : filtered() ? 'No customers match the current filters.' : 'No customers yet.' }}</span></ng-template>
        </ejs-grid>
      </div>
    </section>
    <app-customer-statement-dialog [open]="statementAccount() !== null" [account]="statementAccount()" (closed)="statementAccount.set(null)" />
    <app-phone-issues-dialog [open]="phoneIssuesOpen()" [isAdmin]="isAdmin()" (edit)="editFromIssues($event.id)" (closed)="phoneIssuesOpen.set(false)" />
    <app-customer-dialog [open]="dialogOpen()" [customer]="selected()" [canWrite]="canWrite()" [canSend]="canSend()" (saved)="onSaved($event)" (closed)="dialogOpen.set(false)" />
    <app-import-dialog [open]="importOpen()" kind="customers" title="Import customers from Excel" (closed)="importOpen.set(false)" (saved)="imported($event)" />
  `
})
export class CustomersComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly customers = inject(CustomersService);
  readonly canWrite = computed(() => this.auth.can('customers.write'));
  /** Owner 29 Dec 2026: admins delete a customer added by mistake; the server refuses any customer with payment history. */
  readonly deleting = signal<number | null>(null);
  readonly isAdmin = computed(() => this.auth.isAdmin());
  readonly phoneIssuesOpen = signal(false);
  readonly canSend = computed(() => this.auth.can('messages.send'));
  readonly canStatement = computed(() => this.auth.can('billing.read'));
  readonly statementAccount = signal<string | null>(null);
  readonly grouped = signal(false);
  readonly groupSettings = computed<GroupSettingsModel>(() => ({ columns: this.grouped() ? ['estateName'] : [], showDropArea: false, showGroupedColumn: true }));
  private sortField = '';
  private descending = false;
  readonly items = signal<Customer[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly reactivating = signal<number | null>(null);
  private readonly billing = inject(BillingService);
  private readonly dialogs = inject(DialogService);
  readonly search = signal('');
  readonly status = signal('Active');
  readonly estateId = signal<number | null>(null);
  readonly houseNo = signal('');
  readonly pickupDay = signal('');
  readonly pickupDays = PICKUP_DAYS;
  readonly estates = signal<Estate[]>([]);
  readonly estatesLoading = signal(false);
  readonly filtered = computed(() => !!this.search() || this.estateId() !== null || this.status() !== '' || this.pickupDay() !== '');
  readonly dialogOpen = signal(false);
  readonly importOpen = signal(false);
  /** M34: the whole file was saved; show the new customers. */
  imported(count: number): void {
    this.importOpen.set(false); void this.reload();
    this.dialogs.showMessage('Customers imported', `${count} ${count === 1 ? 'customer' : 'customers'} imported.`);
  }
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
  onEstate(id: number | null): void {
    this.estateId.set(id);
    if (id === null) this.houseNo.set(''); // the house no. filter only applies within an estate
    void this.reload();
  }
  onStatus(value: string): void { this.status.set(value); void this.reload(); }
  onPickupDay(value: string): void { this.pickupDay.set(value); void this.reload(); }
  private debounce(): void { clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => void this.reload(), 300); }

  /** Reset paging and load the first page; stale responses from earlier filters are ignored. */
  async reload(): Promise<void> { await this.fetch(0); }

  /** M32: InActive → Active, adding the year rows and bills they missed (server-side, under the billing lock). */
  async reactivate(c: Customer): Promise<void> {
    if (this.reactivating() !== null) return;
    const ok = await this.dialogs.confirm(`Reactivate ${c.name}?`, 'They become Active and their missed year rows and bills are added.', 'Reactivate', 'Not now');
    if (!ok) return;
    this.reactivating.set(c.id); this.notice.set(''); this.error.set('');
    try {
      const r = await this.billing.reactivate(c.id);
      this.notice.set(`${c.name} is active again. ` + (r.yearsAdded.length ? `Added: ${r.yearsAdded.join(', ')}.` : 'No year rows were needed.'));
      await this.reload();
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The customer could not be reactivated.'); }
    finally { this.reactivating.set(null); }
  }
  async remove(c: Customer): Promise<void> {
    if (this.deleting() !== null) return;
    const ok = await this.dialogs.confirm(`Delete ${c.name} (${c.account})?`,
      'The customer, their billing rows and opening balance line are removed for good. Only possible when they have no payment history at all.', 'Delete customer', 'Keep');
    if (!ok) return;
    this.deleting.set(c.id); this.notice.set(''); this.error.set('');
    try {
      await this.customers.remove(c.id, c.account);
      this.notice.set(`${c.name} (${c.account}) was deleted.`);
      await this.reload();
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The customer could not be deleted.'); }
    finally { this.deleting.set(null); }
  }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.customers.list(this.search(), this.status(), this.estateId(), this.houseNo(), skip, PAGE, this.sortField, this.descending, this.grouped(), this.pickupDay());
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Customers could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  sorted(args: SortEventArgs): void {
    if (args.requestType !== 'sorting') return;
    const field = args.columnName ?? '';
    const descending = args.direction === 'Descending';
    if (field === this.sortField && descending === this.descending) return;
    this.sortField = field; this.descending = descending;
    void this.reload();
  }
  groupEstate(value: boolean): void { this.grouped.set(value); void this.reload(); }
  doubleClick(args: RecordDoubleClickEventArgs): void {
    const row = args.rowData as Customer | undefined;
    if (row?.id) this.openCustomer(row);
  }
  rowBound(args: RowDataBoundEventArgs): void {
    const row = args.row as HTMLElement | undefined;
    const noCharges = (args.data as Customer)?.charges === 0;
    row?.classList.toggle('customer-no-charges', noCharges);
    if (row) row.title = noCharges ? 'No charges set' : '';
  }

  openNew(): void { this.selected.set(null); this.dialogOpen.set(true); }
  openCustomer(customer: Customer): void { this.selected.set(customer); this.dialogOpen.set(true); }
  /** M28: a customer chosen on the phone fix list opens in the normal edit dialog; the fix list closes so only one dialog is open. */
  async editFromIssues(id: number): Promise<void> {
    try { const customer = await this.customers.get(id); this.phoneIssuesOpen.set(false); this.openCustomer(customer); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The customer could not be loaded.'); }
  }
  onSaved(_customer: Customer): void {
    // An edit can move a customer between filters, estate groups or sorted pages.
    void this.reload();
  }
}
