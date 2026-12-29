import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal, viewChild } from '@angular/core';
import {
  AggregateColumnDirective, AggregateColumnsDirective, AggregateDirective, AggregatesDirective, AggregateService, ColumnDirective, ColumnsDirective,
  ExcelExportService, FreezeService, GridComponent, GroupService, GroupSettingsModel, QueryCellInfoEventArgs, RecordDoubleClickEventArgs, ReorderService, ResizeService,
  RowSelectEventArgs, SortService
} from '@syncfusion/ej2-angular-grids';
import { DropDownButtonComponent, ItemModel, MenuEventArgs } from '@syncfusion/ej2-angular-splitbuttons';
import { ApiError, Estate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BalanceMode, OpeningBalanceDialogComponent } from '../opening-balances/opening-balance-dialog.component';
import { monthlyReport } from './billing-pdf';
import {
  BillingMonthlyPage, BillingMonthlyQuery, BillingMonthlyRow, BillingService, MONTH_NAMES, PAYMENT_PERIODS, RegularPayment
} from './billing.service';
import { CustomerStatementDialogComponent } from './customer-statement-dialog.component';
import { CustomerPaymentsDialogComponent } from './customer-payments-dialog.component';
import { MonthEditDialogComponent, MonthEditTarget } from './month-edit-dialog.component';
import { businessYear } from '../../core/business-time';
import { ReceiveRegularPaymentDialogComponent } from './receive-regular-payment-dialog.component';
import { RegularPaymentDialogComponent } from './regular-payment-dialog.component';

const PAGE = 15;
/** A grid row: the server row with January to December as m1 to m12 (one field per grid column). */
type GridRow = BillingMonthlyRow & Record<`m${number}`, number>;
const STATE_TEXT: Record<string, string> = {
  none: 'before the first billed month', skipped: 'nothing paid and the balance owes', short: 'paid less than the charge',
  covered: 'nothing paid, covered by earlier payments', paid: 'paid', future: 'not due yet'
};

/**
 * M13 month by month (port of the desktop GeneralList) on a Syncfusion grid: estate, house number and name order; Name and House
 * frozen on the left for small screens (switchable); a month is judged by the running balance (months due x charges + B/F - paid),
 * so a lump sum that covers later months never shows them as skipped. Double-click a month to set it directly (billing.edit).
 * Sort, reorder and resize columns; group by estate. Everything is under one Actions menu; customer actions use the selected row and
 * double-clicking a name opens that customer's payment history. Print, print with months and Excel take every matching row; the pager
 * loads 15 more at a time. B/F is hidden on screen (still in the Excel file and printouts).
 */
@Component({
  selector: 'app-billing-monthly-tab',
  imports: [DecimalPipe, RecordsPagerComponent, EstatePickerComponent, GridComponent, ColumnsDirective, ColumnDirective, AggregatesDirective, AggregateDirective,
    AggregateColumnsDirective, AggregateColumnDirective, MonthEditDialogComponent, ReceiveRegularPaymentDialogComponent, RegularPaymentDialogComponent,
    OpeningBalanceDialogComponent, PdfPreviewDialogComponent, CustomerPaymentsDialogComponent, CustomerStatementDialogComponent, DropDownButtonComponent],
  providers: [ExcelExportService, FreezeService, AggregateService, ResizeService, SortService, ReorderService, GroupService],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-2">
      <label class="w-20 text-xs">Year
        <select class="mt-0.5" [value]="year()" (change)="set('year', +$any($event.target).value)">
          @for (y of years; track y) { <option [value]="y" [selected]="y === year()">{{ y }}</option> }
        </select>
      </label>
      <div class="w-48 text-xs">Estate
        <app-estate-picker class="mt-0.5" [estates]="estates()" [value]="estateId()" allLabel="All estates" (picked)="set('estateId', $event)" />
      </div>
      <label class="w-48 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Name, account, phone or house" maxlength="100" autocomplete="off" [value]="search()"
          (input)="onSearch($any($event.target).value)" />
      </label>
      <label class="w-32 text-xs">Balance
        <select class="mt-0.5" (change)="set('balance', $any($event.target).value)">
          <option value="" [selected]="balance() === ''">All</option>
          <option value="owing" [selected]="balance() === 'owing'">With balance</option>
          <option value="clear" [selected]="balance() === 'clear'">No balance</option>
        </select>
      </label>
      <label class="w-32 text-xs">Payment period
        <select class="mt-0.5" (change)="set('period', $any($event.target).value ? +$any($event.target).value : null)">
          <option value="" [selected]="period() === null">All</option>
          @for (p of periods; track p.value) { <option [value]="p.value" [selected]="period() === p.value">{{ p.label }}</option> }
        </select>
      </label>
      <label class="flex h-10 items-center gap-2 text-sm">
        <input type="checkbox" class="h-4 w-4" [checked]="gapsOnly()" (change)="set('gapsOnly', $any($event.target).checked)" />Skipped a month only
      </label>
      <label class="flex h-10 items-center gap-2 text-sm" title="Keep Name and House in view while scrolling sideways">
        <input type="checkbox" class="h-4 w-4" [checked]="frozen()" (change)="frozen.set($any($event.target).checked)" />Freeze name &amp; house
      </label>
      <label class="flex h-10 items-center gap-2 text-sm" title="Group the rows by estate">
        <input type="checkbox" class="h-4 w-4" [checked]="grouped()" (change)="groupByEstate($any($event.target).checked)" />Group by estate
      </label>
      <div class="ml-auto flex h-10 items-center gap-3">
        @if (working()) { <span class="text-xs text-slate-600" role="status">{{ working() === 'excel' ? 'Exporting…' : 'Preparing the printout…' }}</span> }
        <button ejs-dropdownbutton type="button" cssClass="e-primary" content="Actions" [items]="actions()" (select)="act($event)"
          [title]="'Select a row for the customer actions. Double-click a name for payment history' + (canEdit() ? ', a month to change it.' : '.')"></button>
      </div>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Month by month">
      <div class="flex shrink-0 flex-wrap items-center gap-x-5 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-1 text-sm">
        @if (page(); as p) {
          <span>Customers: <strong class="tabular-nums">{{ p.total | number }}</strong></span>
          <span>Skipped a month: <strong class="tabular-nums text-red-700">{{ p.customersWithGaps | number }}</strong></span>
          <span class="text-xs text-slate-600">{{ dueText(p) }}</span>
        }
        <app-records-pager class="[&>div]:min-h-0 [&>div]:border-0 [&>div]:px-0 [&>div]:py-0" [loaded]="items().length" [total]="page()?.total ?? null"
          [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading()" (more)="more()" />
        @if (page()) {
          <span class="ml-auto flex flex-wrap items-center gap-3 text-xs text-slate-600">
            <span class="flex items-center gap-1"><span class="inline-block h-3 w-3 rounded-sm border border-red-300 bg-red-100"></span>Skipped (owing)</span>
            <span class="flex items-center gap-1"><span class="inline-block h-3 w-3 rounded-sm border border-amber-300 bg-amber-100"></span>Paid short</span>
            <span class="flex items-center gap-1"><span class="inline-block h-3 w-3 rounded-sm border border-green-300 bg-green-50"></span>Covered by earlier payment</span>
            <span class="flex items-center gap-1"><span class="text-slate-400">·</span>Not billed</span>
          </span>
        }
      </div>
      @if (error()) { <p class="border-b border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800" role="alert">{{ error() }}</p> }
      <div class="relative min-h-0 flex-1">
        @if (!loading() && !error() && items().length === 0 && page()) {
          <p class="absolute inset-x-0 top-16 z-10 text-center text-sm text-slate-500">{{ emptyText() }}</p>
        }
        @for (key of [gridKey()]; track key) {
          <ejs-grid #grid class="billing-grid" height="100%" [dataSource]="rows()" [enableHover]="true" [allowResizing]="true" [allowExcelExport]="true"
            [allowSorting]="true" [allowMultiSorting]="true" [allowReordering]="true" [enableStickyHeader]="true" [allowGrouping]="true"
            [groupSettings]="groupSettings()" [allowTextWrap]="false" gridLines="Both" rowHeight="32" (queryCellInfo)="cellInfo($event)"
            (recordDoubleClick)="doubleClick($event)" (rowSelected)="rowSelected($event)" (rowDeselected)="selected.set(null)">
            <e-columns>
              <e-column field="account" headerText="Account" [visible]="false" [isPrimaryKey]="true" [allowGrouping]="false"></e-column>
              <e-column field="name" headerText="Name" width="190" [freeze]="frozen() ? 'Left' : 'None'" clipMode="EllipsisWithTooltip" [allowGrouping]="false"></e-column>
              <e-column field="houseNo" headerText="House" width="80" [freeze]="frozen() ? 'Left' : 'None'" [allowGrouping]="false" [sortComparer]="houseOrder"></e-column>
              <e-column field="estateName" headerText="Estate" width="120" clipMode="EllipsisWithTooltip"></e-column>
              <e-column field="contact" headerText="Tel" width="110" [allowGrouping]="false"></e-column>
              <e-column field="charges" headerText="Charges" width="84" textAlign="Right" format="N0" [allowGrouping]="false"></e-column>
              <e-column field="bf" headerText="B/F" width="84" textAlign="Right" format="N0" [visible]="false" [allowGrouping]="false"></e-column>
              <e-column field="m1" headerText="Jan" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m2" headerText="Feb" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m3" headerText="Mar" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m4" headerText="Apr" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m5" headerText="May" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m6" headerText="Jun" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m7" headerText="Jul" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m8" headerText="Aug" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m9" headerText="Sep" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m10" headerText="Oct" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m11" headerText="Nov" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="m12" headerText="Dec" width="68" textAlign="Right" format="N0"></e-column>
              <e-column field="paid" headerText="Paid" width="90" textAlign="Right" format="N0"></e-column>
              <e-column field="balance" headerText="Balance" width="96" textAlign="Right" format="N0"></e-column>
              <e-column field="gaps" headerText="Skipped" width="80" textAlign="Right"></e-column>
            </e-columns>
            <e-aggregates>
              <e-aggregate>
                <e-columns>
                  <e-column field="name" type="Custom" [customAggregate]="totalsLabel" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m1" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m2" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m3" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m4" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m5" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m6" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m7" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m8" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m9" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m10" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m11" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="m12" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                  <e-column field="paid" type="Custom" [customAggregate]="monthTotal" footerTemplate="\${Custom}"></e-column>
                </e-columns>
              </e-aggregate>
            </e-aggregates>
          </ejs-grid>
        }
      </div>
    </section>
    <app-month-edit-dialog [open]="editTarget() !== null" [target]="editTarget()" (saved)="reload()" (stale)="reload()" (closed)="editTarget.set(null)" />
    <app-receive-regular-payment-dialog [open]="receiving()" (saved)="paid($event)" (closed)="receiving.set(false)" />
    <app-customer-statement-dialog [open]="statementAccount() !== null" [account]="statementAccount()" [initialYear]="page()?.year ?? year()" (closed)="statementAccount.set(null)" />
    <app-customer-payments-dialog [open]="history() !== null" [customer]="history()" (changed)="reload()" (closed)="history.set(null)" />
    <app-regular-payment-dialog [open]="shownPayment() !== null" [paymentId]="shownPayment()" [justSaved]="true" (changed)="reload()" (closed)="shownPayment.set(null)" />
    <app-opening-balance-dialog [open]="balanceMode() !== null" [mode]="balanceMode() ?? 'opening'" [rowId]="selected()?.rowId ?? null"
      (saved)="reload()" (closed)="balanceMode.set(null)" />
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Month by month ' + year()" (closed)="pdf.set(null)" />
  `
})
export class MonthlyTabComponent implements OnInit, OnDestroy {
  private readonly billing = inject(BillingService);
  private readonly auth = inject(AuthService);
  private readonly renderer = inject(PdfRendererService);
  private readonly grid = viewChild<GridComponent>('grid');
  readonly periods = PAYMENT_PERIODS;
  /** Opens on the current calendar year, also in December (Generate is where next year is prepared). */
  private readonly thisYear = businessYear();
  readonly years = [this.thisYear - 3, this.thisYear - 2, this.thisYear - 1, this.thisYear, this.thisYear + 1];
  readonly year = signal(this.thisYear);
  readonly estateId = signal<number | null>(null);
  readonly search = signal('');
  readonly balance = signal<'' | 'owing' | 'clear'>('');
  readonly period = signal<number | null>(null);
  readonly gapsOnly = signal(false);
  /** Name and House stay in view while scrolling sideways; on by default for small screens. */
  readonly frozen = signal(true);
  readonly gridKey = computed(() => (this.frozen() ? 'frozen' : 'free'));
  /** Grouping is by estate only, switched by the checkbox (no drag-to-group area). */
  readonly grouped = signal(false);
  readonly groupSettings = computed<GroupSettingsModel>(() => ({ columns: this.grouped() ? ['estateName'] : [], showDropArea: false, showGroupedColumn: true }));
  /** House numbers sort as numbers where they are numbers (2 before 10). */
  readonly houseOrder = (a: unknown, b: unknown): number => String(a ?? '').localeCompare(String(b ?? ''), 'en', { numeric: true, sensitivity: 'base' });
  readonly estates = signal<Estate[]>([]);
  readonly page = signal<BillingMonthlyPage | null>(null);
  readonly items = signal<BillingMonthlyRow[]>([]);
  readonly rows = computed<GridRow[]>(() => this.items().map(flatten));
  readonly loading = signal(false);
  readonly error = signal('');
  readonly selected = signal<BillingMonthlyRow | null>(null);
  readonly editTarget = signal<MonthEditTarget | null>(null);
  readonly receiving = signal(false);
  readonly shownPayment = signal<number | null>(null);
  /** The customer whose earlier payments are listed (view and print). */
  readonly history = signal<BillingMonthlyRow | null>(null);
  readonly statementAccount = signal<string | null>(null);
  readonly balanceMode = signal<BalanceMode | null>(null);
  readonly working = signal<'' | 'print' | 'months' | 'excel'>('');
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly canEdit = computed(() => this.auth.can('billing.edit') && (this.page()?.year ?? this.year()) === businessYear());
  readonly canPay = computed(() => this.auth.can('billing.payments') && (this.page()?.year ?? this.year()) === businessYear());
  readonly canBalances = computed(() => this.auth.can('opening-balances.write') && (this.page()?.year ?? this.year()) >= businessYear());
  /** The Actions menu: customer actions need a selected row; listing actions take every matching row. */
  readonly actions = computed<ItemModel[]>(() => {
    const none = !this.selected(), busy = !!this.working(), items: ItemModel[] = [];
    if (this.canPay()) items.push({ id: 'receive', text: 'Receive payment' });
    items.push({ id: 'history', text: 'Payment history (view and print)', disabled: none }, { id: 'statement', text: 'Customer statement (view and print)', disabled: none });
    if (this.canBalances()) items.push({ id: 'charges', text: 'Change charges', disabled: none }, { id: 'opening', text: 'Opening balance', disabled: none });
    items.push({ separator: true }, { id: 'print', text: 'Print', disabled: busy }, { id: 'months', text: 'Print with months', disabled: busy },
      { id: 'excel', text: 'Export to Excel', disabled: busy }, { separator: true }, { id: 'refresh', text: 'Refresh', disabled: this.loading() });
    return items;
  });
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  /** Footer: the server's totals over every matching row (not only the rows loaded so far). */
  readonly monthTotal = (_: unknown, column: { field?: string }): string => {
    const p = this.page(); if (!p) return '';
    const f = column.field ?? '';
    const v = f === 'paid' ? p.monthTotals.reduce((a, b) => a + b, 0) : p.monthTotals[+f.slice(1) - 1] ?? 0;
    return Math.round(v).toLocaleString('en-US');
  };
  readonly totalsLabel = (): string => `Totals (${(this.page()?.total ?? 0).toLocaleString('en-US')})`;

  ngOnInit(): void {
    void this.billing.estateOptions().then(e => this.estates.set(e), () => this.estates.set([]));
    void this.reload();
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  set(name: 'year' | 'estateId' | 'balance' | 'period' | 'gapsOnly', value: unknown): void {
    (this[name] as unknown as { set(v: unknown): void }).set(value);
    void this.reload();
  }
  onSearch(value: string): void { this.search.set(value); clearTimeout(this.timer); this.timer = setTimeout(() => void this.reload(), 300); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private query(): BillingMonthlyQuery {
    return { year: this.year(), estateId: this.estateId(), search: this.search(), gapsOnly: this.gapsOnly(), balance: this.balance(), period: this.period() };
  }

  /** Colours a month cell by its state and blanks months before the first billed month. */
  cellInfo(args: QueryCellInfoEventArgs): void {
    const field = args.column?.field ?? '', cell = args.cell as HTMLElement | undefined, row = args.data as GridRow | undefined;
    if (!cell || !row) return;
    if (field === 'balance') { cell.classList.add(row.balance > 0 ? 'bm-owing' : 'bm-clear'); return; }
    if (field === 'gaps') { if (row.gaps > 0) cell.classList.add('bm-owing'); else cell.textContent = ''; return; }
    if (!/^m\d+$/.test(field)) return;
    const i = +field.slice(1) - 1, state = row.states[i];
    cell.classList.add(`bm-${state}`);
    if (this.canEdit()) cell.classList.add('bm-editable');
    cell.setAttribute('title', `${MONTH_NAMES[i]}: ${STATE_TEXT[state] ?? state}${this.canEdit() ? ' · double-click to change' : ''}`);
    // Owner 29 Dec 2026: every generated month shows its value, 0 included; only months before the first billed month show a dot.
    if (state === 'none' && !row.months[i]) cell.textContent = '·';
  }

/** A month: change it (billing.edit). Anywhere else on the row: that customer's payment history. */
  doubleClick(args: RecordDoubleClickEventArgs): void {
    const field = args.column?.field ?? '', row = args.rowData as GridRow | undefined;
    const original = row ? this.items().find(r => r.rowId === row.rowId) : undefined; if (!original) return;
    if (!/^m\d+$/.test(field)) { this.history.set(original); return; }
    const year = this.page()?.year ?? this.year();
    if (this.canEdit() && year === businessYear()) this.editTarget.set({ row: original, year, month: +field.slice(1) });
  }

  rowSelected(args: RowSelectEventArgs): void {
    const row = args.data as GridRow | undefined;
    this.selected.set(row ? this.items().find(r => r.rowId === row.rowId) ?? null : null);
  }

  act(args: MenuEventArgs): void {
    const selected = this.selected();
    switch (args.item.id) {
      case 'receive': this.receiving.set(true); break;
      case 'history': if (selected) this.history.set(selected); break;
      case 'statement': if (selected) this.statementAccount.set(selected.account); break;
      case 'charges': case 'opening': if (selected) this.balanceMode.set(args.item.id as BalanceMode); break;
      case 'print': void this.print(false); break;
      case 'months': void this.print(true); break;
      case 'excel': void this.excel(); break;
      case 'refresh': void this.reload(); break;
    }
  }
  groupByEstate(on: boolean): void { this.grouped.set(on); }
  paid(p: RegularPayment): void { this.shownPayment.set(p.id); void this.reload(); }

  emptyText(): string {
    return this.gapsOnly() ? `No customer skipped a month in ${this.year()}.` : `No active customer matches, or ${this.year()} is not generated yet.`;
  }
  dueText(p: BillingMonthlyPage): string {
    if (p.upToMonth === 0) return `No month of ${p.year} is due yet.`;
    return p.upToMonth === 12 ? `All twelve months of ${p.year} are due.` : `Due so far: January to ${MONTH_NAMES[p.upToMonth - 1]} ${p.year}.`;
  }

  private scope(): string {
    const parts = [this.estateId() !== null ? this.estates().find(e => e.id === this.estateId())?.name ?? 'One estate' : 'All estates'];
    if (this.balance()) parts.push(this.balance() === 'owing' ? 'with balance' : 'no balance');
    if (this.period() !== null) parts.push(PAYMENT_PERIODS.find(p => p.value === this.period())?.label.toLowerCase() ?? '');
    if (this.gapsOnly()) parts.push('skipped a month');
    if (this.search().trim()) parts.push(`"${this.search().trim()}"`);
    return parts.join(', ');
  }

  async print(withMonths: boolean): Promise<void> {
    if (this.working()) return;
    this.working.set(withMonths ? 'months' : 'print'); this.error.set('');
    try {
      const [all, header] = await Promise.all([this.billing.monthly(this.query(), 0, 0, true), this.billing.printHeader()]);
      this.pdf.set(await this.renderer.renderTableReport(monthlyReport(header, all, this.scope(), withMonths)));
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The list could not be printed.'); }
    finally { this.working.set(''); }
  }

  async excel(): Promise<void> {
    const grid = this.grid(); if (this.working() || !grid) return;
    this.working.set('excel'); this.error.set('');
    try {
      const all = await this.billing.monthly(this.query(), 0, 0, true);
      const title = `Month by month ${all.year} · ${this.scope()} · ${all.total} customers`;
      await grid.excelExport({
        dataSource: all.items.map(flatten), includeHiddenColumn: true, fileName: `month-by-month-${all.year}.xlsx`,
        header: { headerRows: 2, rows: [{ index: 1, cells: [{ index: 1, colSpan: 8, value: title, style: { bold: true, fontSize: 13 } }] }] }
      });
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The Excel file could not be created.'); }
    finally { this.working.set(''); }
  }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.page.set(null); this.selected.set(null); }
    try {
      const page = await this.billing.monthly(this.query(), skip, PAGE);
      if (ticket !== this.request) return;
      this.page.set(page);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.rowId === i.rowId))]);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The months could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}

function flatten(r: BillingMonthlyRow): GridRow {
  const row = { ...r } as GridRow;
  r.months.forEach((v, i) => { row[`m${i + 1}`] = v; });
  return row;
}
