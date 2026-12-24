import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ColumnDirective, ColumnsDirective, GridComponent, ResizeService } from '@syncfusion/ej2-angular-grids';
import { ApiError, Estate } from '../../api';
import { businessDate } from '../../core/business-time';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { formatDate, PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { BillingService } from './billing.service';
import { collectionDayTotalsPdf, collectionsPdf, collectionsWorkbook, completeCollections, customerName } from './collections-report';
import { CollectionFilters, CollectionRow, CollectionsPage, CollectionsService } from './collections.service';
import { StatementExcelService } from './statement-excel.service';

type Row = CollectionRow & { customer: string; day: string };
const KNOWN_MODES = ['MPESA', 'CASH', 'Not recorded'];

/**
 * M20 Customers › Billing › Collections by date (desktop PaidByDate / ReportPaidByDate): every recorded payment, desktop and web, by entry date,
 * newest first, with totals by day and by mode, print grouped by day and Excel. Read only, billing.read.
 */
@Component({
  selector: 'app-collections', host: { class: 'workspace-screen' },
  imports: [DecimalPipe, EstatePickerComponent, IconComponent, RecordsPagerComponent, GridComponent, ColumnsDirective, ColumnDirective, PdfPreviewDialogComponent],
  providers: [ResizeService],
  template: `
    <header class="shrink-0 px-4 pt-4 pb-2">
      <h1 class="mb-2 flex items-center gap-2 text-lg font-semibold"><app-icon name="balance" class="h-6 w-6 text-blue-700" />Collections by date</h1>
      <div class="flex flex-wrap items-end gap-2">
        <label class="w-36 text-xs">From<input class="mt-1" type="date" [value]="filters().from" [max]="filters().to" [readOnly]="!!working()" (change)="set({ from: $any($event.target).value })" /></label>
        <label class="w-36 text-xs">To<input class="mt-1" type="date" [value]="filters().to" [min]="filters().from" [readOnly]="!!working()" (change)="set({ to: $any($event.target).value })" /></label>
        <label class="w-56 text-xs">Estate<app-estate-picker class="mt-1" [estates]="estates()" [value]="filters().estateId" [loading]="optionsLoading()" [disabled]="!!working()" allLabel="All estates" (picked)="set({ estateId: $event })" /></label>
        <label class="w-36 text-xs">Mode
          <select class="mt-1" [attr.disabled]="working() ? '' : null" (change)="set({ mode: $any($event.target).value })">
            <option value="" [selected]="!filters().mode">All modes</option>
            @for (m of modes(); track m) { <option [value]="m" [selected]="filters().mode === m">{{ m }}</option> }
          </select>
        </label>
        <label class="min-w-40 flex-1 text-xs">Search<input class="mt-1" type="search" maxlength="100" placeholder="Name, account or reference" autocomplete="off" [readOnly]="!!working()" (input)="searchChanged($any($event.target).value)" /></label>
        <button type="button" class="secondary" [disabled]="loading() || !!working()" (click)="refresh()">Refresh</button>
        <button type="button" class="secondary" [disabled]="loading() || !!working() || !page()?.total" (click)="output('excel')">{{ working() === 'excel' ? 'Exporting…' : 'Excel' }}</button>
        <button type="button" class="primary" [disabled]="loading() || !!working() || !page()?.total" (click)="output('print')">{{ working() === 'print' ? 'Preparing…' : 'Print' }}</button>
        <button type="button" class="primary" [disabled]="loading() || !!working() || !rangePage()?.total" [title]="day() ? 'Totals for the chosen day' : 'Totals for each day in the range'" (click)="printDayTotals()">{{ working() === 'totals' ? 'Preparing…' : 'Print day totals' }}</button>
      </div>
      @if (optionsError()) { <p role="alert" class="mt-2 text-sm text-red-800">{{ optionsError() }} <button class="secondary" type="button" [disabled]="optionsLoading()" (click)="loadEstates()">Retry estates</button></p> }
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Collections by date">
      @if (page(); as p) {
        <div class="flex shrink-0 flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <span>{{ day() ? dateText(day()!) + ' only' : 'Total collected' }}: <strong class="tabular-nums">{{ p.totalAmount | number: '1.2-2' }}</strong> <span class="text-xs text-slate-500">({{ p.total }} payments, {{ p.byDay.length }} days)</span></span>
          @for (m of p.byMode; track m.mode) {
            <span>{{ m.mode }}: <strong class="tabular-nums">{{ m.amount | number: '1.2-2' }}</strong> <span class="text-xs text-slate-500">({{ m.count }})</span></span>
          }
        </div>
      }
      @if (error()) { <p role="alert" class="shrink-0 border-b border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800">{{ error() }}</p> }
      <div class="flex min-h-0 flex-1">
        <aside class="flex w-80 shrink-0 flex-col border-r border-slate-200" aria-label="Totals by day">
          <p class="shrink-0 border-b border-slate-200 px-3 py-1.5 text-xs font-semibold text-slate-600">By day · choose a day to show only that day</p>
          <div class="min-h-0 flex-1 overflow-y-auto text-sm" role="radiogroup" aria-label="Show payments for">
            @if (rangePage(); as r) {
              <label class="flex cursor-pointer items-center gap-2 border-b border-slate-200 px-3 py-1.5 font-medium hover:bg-blue-50" [class.bg-blue-100]="!day()">
                <input type="radio" name="collection-day" class="h-4 w-4 shrink-0" [checked]="!day()" [disabled]="!!working()" (change)="showDay(null)" />
                <span class="flex-1">All days <span class="text-xs font-normal text-slate-500">({{ r.byDay.length }})</span></span>
                <span class="w-12 text-right text-xs text-slate-500 tabular-nums">{{ r.total }}</span>
                <span class="w-24 text-right tabular-nums" [class.text-red-700]="r.totalAmount < 0">{{ r.totalAmount | number: '1.2-2' }}</span>
              </label>
              @for (d of r.byDay; track d.date) {
                <label class="flex cursor-pointer items-center gap-2 px-3 py-1.5 hover:bg-blue-50" [class.bg-blue-100]="day() === d.date.slice(0, 10)">
                  <input type="radio" name="collection-day" class="h-4 w-4 shrink-0" [checked]="day() === d.date.slice(0, 10)" [disabled]="!!working()" (change)="showDay(d.date)" />
                  <span class="flex-1">{{ dateText(d.date) }}</span>
                  <span class="w-12 text-right text-xs text-slate-500 tabular-nums">{{ d.count }}</span>
                  <span class="w-24 text-right tabular-nums" [class.text-red-700]="d.amount < 0">{{ d.amount | number: '1.2-2' }}</span>
                </label>
              }
            } @else { <p class="px-3 py-2 text-xs text-slate-500">{{ loading() ? 'Loading…' : 'No days.' }}</p> }
          </div>
        </aside>
        <div class="flex min-w-0 flex-1 flex-col">
          <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading() || !!working()" (more)="more()" />
          <div class="min-h-0 flex-1 overflow-hidden" [attr.aria-busy]="loading()">
            <ejs-grid class="billing-grid" height="100%" [dataSource]="rows()" [allowResizing]="true" [enableStickyHeader]="true" [enableHover]="true" gridLines="Both" rowHeight="32">
              <e-columns>
                <e-column field="id" [isPrimaryKey]="true" [visible]="false"></e-column>
                <e-column field="day" headerText="Entry date" width="95"></e-column>
                <e-column field="customer" headerText="Customer" width="190" clipMode="EllipsisWithTooltip"><ng-template #template let-r><span [class.italic]="!r.name" [class.text-amber-800]="!r.name">{{ r.customer }}</span></ng-template></e-column>
                <e-column field="account" headerText="Account" width="95" [visible]="false"></e-column>
                <e-column field="estateName" headerText="Estate" width="125" clipMode="EllipsisWithTooltip"></e-column>
                <e-column field="paidMonth" headerText="For month" width="105"></e-column>
                <e-column field="mode" headerText="Mode" width="85"></e-column>
                <e-column field="reference" headerText="Reference" width="110"></e-column>
                <e-column field="mpesaDate" headerText="M-Pesa date" width="105"></e-column>
                <e-column field="amount" headerText="Amount" width="105" textAlign="Right"><ng-template #template let-r><span class="tabular-nums" [class.text-red-700]="r.amount < 0">{{ r.amount | number: '1.2-2' }}</span></ng-template></e-column>
                <e-column field="username" headerText="By" width="90"></e-column>
              </e-columns>
              <ng-template #emptyRecordTemplate><span role="status">{{ loading() ? 'Loading payments…' : error() ? 'The payments could not be loaded.' : 'No payments for these dates and filters.' }}</span></ng-template>
            </ejs-grid>
          </div>
        </div>
      </div>
      <p class="shrink-0 border-t border-slate-200 px-3 py-1.5 text-xs text-slate-500">Every recorded payment, desktop and web, by the date it was entered. Reversals show as negative amounts. Totals cover all matching payments; print and Excel include them all (up to 20,000).</p>
    </section>
    <app-pdf-preview-dialog [pdf]="pdf()" title="Collections by date" (closed)="pdf.set(null)" />`
})
export class CollectionsComponent implements OnInit, OnDestroy {
  private readonly reports = inject(CollectionsService);
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  private readonly excel = inject(StatementExcelService);
  readonly filters = signal<CollectionFilters>({ from: businessDate(), to: businessDate(), estateId: null, mode: '', search: '' });
  readonly page = signal<CollectionsPage | null>(null);
  readonly items = signal<CollectionRow[]>([]);
  readonly rows = computed<Row[]>(() => this.items().map(row => ({ ...row, customer: customerName(row), day: formatDate(row.entryDate) })));
  readonly seenModes = signal<string[]>([]);
  readonly modes = computed(() => [...new Set([...KNOWN_MODES, ...this.seenModes()])].sort());
  readonly estates = signal<Estate[]>([]);
  readonly optionsLoading = signal(false);
  readonly optionsError = signal('');
  readonly loading = signal(false);
  readonly working = signal<'' | 'print' | 'excel' | 'totals'>('');
  /** The day chosen in the By day list; the From/To range stays as entered so All days goes back to it. */
  readonly day = signal<string | null>(null);
  /** The last result for the whole From/To range: the By day list and the day totals print. */
  readonly rangePage = signal<CollectionsPage | null>(null);
  readonly error = signal('');
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly dateText = formatDate;
  private request = 0;
  private workRequest = 0;
  private optionsRequest = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.loadEstates(); void this.reload(); }
  ngOnDestroy(): void { ++this.request; ++this.workRequest; ++this.optionsRequest; clearTimeout(this.timer); }

  async loadEstates(): Promise<void> {
    const ticket = ++this.optionsRequest; this.optionsLoading.set(true); this.optionsError.set('');
    try { const estates = await this.billing.estateOptions(); if (ticket === this.optionsRequest) this.estates.set(estates); }
    catch (error) { if (ticket === this.optionsRequest) this.optionsError.set(this.message(error, 'Estates could not be loaded.')); }
    finally { if (ticket === this.optionsRequest) this.optionsLoading.set(false); }
  }

  set(change: Partial<CollectionFilters>): void { this.filters.update(f => ({ ...f, ...change })); this.day.set(null); this.rangePage.set(null); void this.reload(); }
  showDay(date: string | null): void { if (this.working()) return; this.day.set(date ? date.slice(0, 10) : null); void this.reload(); }
  /** The filters actually queried: the chosen day, or the whole range. */
  private query(): CollectionFilters { const f = this.filters(), day = this.day(); return day ? { ...f, from: day, to: day } : f; }
  searchChanged(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => this.set({ search: value.trim() }), 300); }
  /** Refresh keeps the chosen day and also refreshes the By day list for the whole range. */
  async refresh(): Promise<void> {
    const day = this.day(); await this.reload();
    if (!day || this.day() !== day || this.error()) return;
    const ticket = this.request;
    try { const range = await this.reports.get(this.filters(), 0); if (ticket === this.request && this.day() === day) this.rangePage.set(range); }
    catch (error) { if (ticket === this.request) this.error.set(this.message(error, 'The By day list could not be refreshed.')); }
  }
  reload(): Promise<void> { clearTimeout(this.timer); return this.fetch(0); }
  more(): void { if (!this.loading() && !this.working()) void this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    if (this.working()) return;
    const ticket = ++this.request, f = this.query(), wholeRange = !this.day();
    if (skip === 0) { this.page.set(null); this.items.set([]); }
    this.error.set('');
    if (!f.from || !f.to || f.from > f.to) { this.error.set('Choose a From date on or before the To date.'); return; }
    this.loading.set(true);
    try {
      const page = await this.reports.get(f, skip);
      if (ticket !== this.request) return;
      const previous = this.page();
      if (skip > 0 && previous && (page.total !== previous.total || page.totalAmount !== previous.totalAmount)) {
        this.error.set('Payments were recorded while loading. Refresh the list.'); return;
      }
      this.page.set(page);
      if (skip === 0 && wholeRange) this.rangePage.set(page);
      this.seenModes.update(seen => [...new Set([...seen, ...page.byMode.map(m => m.mode)])]);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(row => !this.items().some(old => old.id === row.id))]);
    } catch (error) { if (ticket === this.request) this.error.set(this.message(error, 'Payments could not be loaded.')); }
    finally { if (ticket === this.request) this.loading.set(false); }
  }

  async output(kind: 'print' | 'excel'): Promise<void> {
    if (this.working() || this.loading() || !this.page()?.total) return;
    const f = this.query(), ticket = ++this.workRequest;
    this.working.set(kind); this.error.set('');
    try {
      const [header, page] = await Promise.all([this.billing.printHeader(), this.reports.get(f, 0, true)]);
      completeCollections(page);
      if (kind === 'print') { const pdf = await this.renderer.renderTableReport(collectionsPdf(header, page)); if (ticket === this.workRequest) this.pdf.set(pdf); }
      else { const file = await this.excel.render(collectionsWorkbook(page, header), `collections-${f.from}-to-${f.to}`); if (ticket === this.workRequest) this.excel.download(file); }
    } catch (error) { if (ticket === this.workRequest) this.error.set(this.message(error, error instanceof Error ? error.message : 'The report could not be produced.')); }
    finally { if (ticket === this.workRequest) this.working.set(''); }
  }

  /** Prints the totals of what is selected: the chosen day, or every day in the From/To range. */
  async printDayTotals(): Promise<void> {
    const range = this.day() ? this.page() : this.rangePage();
    if (this.working() || this.loading() || !range?.total) return;
    const ticket = ++this.workRequest;
    this.working.set('totals'); this.error.set('');
    try {
      const header = await this.billing.printHeader();
      const pdf = await this.renderer.renderTableReport(collectionDayTotalsPdf(header, range));
      if (ticket === this.workRequest) this.pdf.set(pdf);
    } catch (error) { if (ticket === this.workRequest) this.error.set(this.message(error, error instanceof Error ? error.message : 'The report could not be produced.')); }
    finally { if (ticket === this.workRequest) this.working.set(''); }
  }

  private message(error: unknown, fallback: string): string { return error instanceof ApiError ? error.detail || error.message : fallback; }
}
