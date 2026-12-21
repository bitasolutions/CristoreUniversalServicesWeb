import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal, viewChild } from '@angular/core';
import {
  ColumnDirective, ColumnsDirective, ExcelExportService, FreezeService, GridComponent, QueryCellInfoEventArgs, RecordDoubleClickEventArgs, ResizeService
} from '@syncfusion/ej2-angular-grids';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { formatDate, PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { isoDate, monthAgo } from '../accounts/accounts.service';
import { MONEY_MODES } from '../money/money.service';
import { entriesReport, entryAmount } from './billing-pdf';
import { BillingService, MONTHS, PaymentEntry, PaymentEntryFilter, PaymentEntryPage, RegularPayment } from './billing.service';
import { MonthEditViewDialogComponent } from './month-edit-view-dialog.component';
import { ReceiveRegularPaymentDialogComponent } from './receive-regular-payment-dialog.component';
import { RegularPaymentDialogComponent } from './regular-payment-dialog.component';

const PAGE = 15;
/** A grid row with the display fields the grid sorts nothing on (the server orders by when it was recorded, newest first). */
type EntryRow = PaymentEntry & { key: string; dateText: string; forMonth: string; amountText: string; status: string };
/** Excel and print take at most this many entries; narrow the dates for more. */
const ALL = 5000;

/**
 * M13 Customers › Billing › Payments (the payment entries list): every regular payment and every month change, newest first, with the mode of payment and the
 * account it went into, totals by mode, print and Excel. Open an entry for its details, what it changed, its receipt and (for a
 * payment) Reverse. Read with billing.read; Receive payment needs billing.payments.
 */
@Component({
  selector: 'app-payment-entries-page',
  imports: [DecimalPipe, IconComponent, RecordsPagerComponent, GridComponent, ColumnsDirective, ColumnDirective, PdfPreviewDialogComponent,
    ReceiveRegularPaymentDialogComponent, RegularPaymentDialogComponent, MonthEditViewDialogComponent],
  providers: [ExcelExportService, FreezeService, ResizeService],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-3 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="balance" class="h-6 w-6 text-blue-700" />Billing<span class="font-normal text-slate-400" aria-hidden="true">›</span>Payments</h1>
      <span class="text-sm text-slate-500">Regular payments and month changes, newest first.</span>
      @if (canReceive()) { <button type="button" class="primary ml-auto" (click)="receiving.set(true)">Receive payment</button> }
    </header>
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-36 text-xs">From<input class="mt-0.5" type="date" [value]="filter().from" [max]="filter().to || today" (change)="set({ from: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">To<input class="mt-0.5" type="date" [value]="filter().to" [min]="filter().from" [max]="today" (change)="set({ to: $any($event.target).value })" /></label>
      <label class="w-36 text-xs">Mode of payment
        <select class="mt-0.5" (change)="set({ mode: $any($event.target).value })">
          <option value="" [selected]="filter().mode === ''">All modes</option>
          @for (m of modes; track m) { <option [value]="m" [selected]="filter().mode === m">{{ m }}</option> }
        </select>
      </label>
      <label class="w-36 text-xs">Entry
        <select class="mt-0.5" (change)="set({ kind: $any($event.target).value })">
          <option value="" [selected]="filter().kind === ''">All entries</option>
          <option value="Payment" [selected]="filter().kind === 'Payment'">Payments</option>
          <option value="Edit" [selected]="filter().kind === 'Edit'">Month changes</option>
        </select>
      </label>
      <label class="min-w-40 flex-1 text-xs">Search
        <input class="mt-0.5" type="search" placeholder="Number, account, name, reference" [value]="filter().search" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" />
      </label>
      <button type="button" class="secondary" [disabled]="!!working()" (click)="print()">{{ working() === 'print' ? 'Preparing…' : 'Print' }}</button>
      <button type="button" class="secondary" [disabled]="!!working()" (click)="excel()">{{ working() === 'excel' ? 'Exporting…' : 'Excel' }}</button>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Payment entries">
      @if (page(); as p) {
        <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <span>Total: <strong class="tabular-nums">{{ p.totalAmount | number: '1.2-2' }}</strong></span>
          @for (m of p.byMode; track m.mode) {
            <span>{{ m.mode }}: <strong class="tabular-nums">{{ m.amount | number: '1.2-2' }}</strong> <span class="text-xs text-slate-500">({{ m.count }})</span></span>
          }
          <span class="text-xs text-slate-500">Reversed payments not counted.</span>
        </div>
      }
      @if (error()) { <p class="border-b border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800" role="alert">{{ error() }}</p> }
      <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="relative min-h-0 flex-1">
        @if (!loading() && !error() && items().length === 0 && page()) {
          <p class="absolute inset-x-0 top-16 z-10 text-center text-sm text-slate-500">No entries for these filters.</p>
        }
        <ejs-grid #grid class="billing-grid" height="100%" [dataSource]="rows()" [enableHover]="true" [allowResizing]="true" [allowExcelExport]="true"
          gridLines="Horizontal" rowHeight="34" (queryCellInfo)="cellInfo($event)" (recordDoubleClick)="doubleClick($event)">
          <e-columns>
            <e-column field="key" [visible]="false" [isPrimaryKey]="true"></e-column>
            <e-column field="dateText" headerText="Date" width="104"></e-column>
            <e-column field="number" headerText="Number" width="110" freeze="Left"></e-column>
            <e-column field="name" headerText="Customer" width="190" clipMode="EllipsisWithTooltip" freeze="Left"></e-column>
            <e-column field="account" headerText="Account" width="96"></e-column>
            <e-column field="forMonth" headerText="For" width="90"></e-column>
            <e-column field="mode" headerText="Mode" width="110"></e-column>
            <e-column field="accountName" headerText="Into" width="130" clipMode="EllipsisWithTooltip"></e-column>
            <e-column field="reference" headerText="Reference" width="120"></e-column>
            <e-column field="amountText" headerText="Amount" width="110" textAlign="Right"></e-column>
            <e-column field="username" headerText="By" width="100"></e-column>
            <e-column field="status" headerText="Entry" width="200" clipMode="EllipsisWithTooltip"></e-column>
          </e-columns>
        </ejs-grid>
      </div>
      <p class="shrink-0 border-t border-slate-200 px-3 py-1.5 text-xs text-slate-500">Double-click an entry to open it: details, what it changed, print and (payments) reverse.</p>
    </section>
    <app-receive-regular-payment-dialog [open]="receiving()" (saved)="received($event)" (closed)="receiving.set(false)" />
    <app-regular-payment-dialog [open]="paymentId() !== null" [paymentId]="paymentId()" [justSaved]="justSaved()" (changed)="reload()" (closed)="paymentId.set(null)" />
    <app-month-edit-view-dialog [open]="editId() !== null" [editId]="editId()" (closed)="editId.set(null)" />
    <app-pdf-preview-dialog [pdf]="pdf()" title="Payment entries" (closed)="pdf.set(null)" />
  `
})
export class PaymentEntriesPageComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  private readonly grid = viewChild<GridComponent>('grid');
  readonly today = isoDate();
  readonly modes = MONEY_MODES;
  readonly canReceive = computed(() => this.auth.can('billing.payments'));
  readonly filter = signal<PaymentEntryFilter>({ search: '', from: monthAgo(), to: isoDate(), mode: '', kind: '' });
  readonly page = signal<PaymentEntryPage | null>(null);
  readonly items = signal<PaymentEntry[]>([]);
  readonly rows = computed<EntryRow[]>(() => this.items().map(toRow));
  readonly loading = signal(false);
  readonly error = signal('');
  readonly working = signal<'' | 'print' | 'excel'>('');
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly receiving = signal(false);
  readonly paymentId = signal<number | null>(null);
  readonly justSaved = signal(false);
  readonly editId = signal<number | null>(null);
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.timer); }
  set(change: Partial<PaymentEntryFilter>): void { this.filter.update(f => ({ ...f, ...change })); void this.reload(); }
  onSearch(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.set({ search: value }), 300); }
  received(p: RegularPayment): void { void this.reload(); this.justSaved.set(true); this.paymentId.set(p.id); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  open(e: PaymentEntry): void {
    if (e.kind === 'Edit') this.editId.set(e.id);
    else { this.justSaved.set(false); this.paymentId.set(e.id); }
  }

  doubleClick(args: RecordDoubleClickEventArgs): void { const r = args.rowData as EntryRow | undefined; if (r) this.open(r); }

  cellInfo(args: QueryCellInfoEventArgs): void {
    const row = args.data as EntryRow | undefined, cell = args.cell as HTMLElement | undefined, field = args.column?.field;
    if (!row || !cell) return;
    if (row.reversed) cell.classList.add('be-reversed');
    if (field === 'amountText' && row.kind === 'Edit') cell.classList.add(row.amount >= 0 ? 'be-rise' : 'be-drop');
    if (field === 'status' && row.kind === 'Edit') cell.classList.add('be-edit');
  }

  async print(): Promise<void> {
    if (this.working()) return;
    this.working.set('print'); this.error.set('');
    try {
      const [all, header] = await Promise.all([this.everything(), this.billing.printHeader()]);
      this.pdf.set(await this.renderer.renderTableReport(entriesReport(header, all, this.filter())));
      if (all.total > all.items.length) this.error.set(`Printed the newest ${all.items.length} of ${all.total} entries. Narrow the dates to print the rest.`);
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The list could not be printed.'); }
    finally { this.working.set(''); }
  }

  async excel(): Promise<void> {
    const grid = this.grid(); if (this.working() || !grid) return;
    this.working.set('excel'); this.error.set('');
    try {
      const all = await this.everything();
      const f = this.filter();
      await grid.excelExport({
        dataSource: all.items.map(toRow), fileName: `payment-entries-${f.from || 'start'}-to-${f.to || 'today'}.xlsx`,
        header: { headerRows: 2, rows: [{ index: 1, cells: [{ index: 1, colSpan: 6, value: `Payment entries ${f.from} to ${f.to}${f.mode ? ' · ' + f.mode : ''} · total ${all.totalAmount.toLocaleString('en-US')}`, style: { bold: true, fontSize: 13 } }] }] }
      });
      if (all.total > all.items.length) this.error.set(`Exported the newest ${all.items.length} of ${all.total} entries. Narrow the dates to export the rest.`);
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The Excel file could not be created.'); }
    finally { this.working.set(''); }
  }

  /** Every matching entry for print and Excel, 100 at a time (the server's page limit), newest first, at most ALL. */
  private async everything(): Promise<PaymentEntryPage> {
    const first = await this.billing.entries(this.filter(), 0, 100);
    const items = [...first.items];
    while (items.length < Math.min(first.total, ALL)) {
      const next = await this.billing.entries(this.filter(), items.length, 100);
      if (next.items.length === 0) break;
      items.push(...next.items);
    }
    return { ...first, items };
  }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.page.set(null); }
    try {
      const page = await this.billing.entries(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.page.set(page);
      const key = (e: PaymentEntry) => e.kind + e.id;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => key(x) === key(i)))]);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The entries could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}

function toRow(e: PaymentEntry): EntryRow {
  const status = e.reversed ? 'Reversed' : e.kind === 'Edit'
    ? `Changed ${Math.round(e.before ?? 0).toLocaleString('en-US')} → ${Math.round(e.after ?? 0).toLocaleString('en-US')}: ${e.note ?? ''}`
    : e.note || 'Payment';
  return { ...e, key: e.kind + e.id, dateText: formatDate(e.date), forMonth: `${MONTHS[e.month - 1]} ${e.year}`, amountText: entryAmount(e), status };
}
