import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, Estate } from '../../api';
import { businessYear } from '../../core/business-time';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { BillingService } from './billing.service';
import { CustomerStatementDialogComponent } from './customer-statement-dialog.component';
import { statementReport } from './statement-pdf';
import { StatementExcelService } from './statement-excel.service';
import { estateStatementWorkbook } from './statement-workbook';
import { CustomerStatementPage, EstateStatementPage, StatementsService } from './statements.service';

@Component({
  selector: 'app-estate-statements', host: { class: 'workspace-screen' },
  imports: [DecimalPipe, ReactiveFormsModule, EstatePickerComponent, IconComponent, RecordsPagerComponent, PdfPreviewDialogComponent, CustomerStatementDialogComponent],
  template: `
    <header class="shrink-0 px-4 pt-4 pb-3">
      <h1 class="mb-2 flex items-center gap-2 text-lg font-semibold"><app-icon name="balance" class="h-6 w-6 text-blue-700" />Estate statements</h1>
      <form class="flex flex-wrap items-end gap-2" [formGroup]="filters" (ngSubmit)="reload()">
        <label class="w-64 text-xs">Estate
          <app-estate-picker class="mt-1" [estates]="estates()" [value]="filters.controls.estateId.value" [loading]="estatesLoading()" [disabled]="busy()" (picked)="pickEstate($event)" />
        </label>
        <label class="w-28 text-xs">Billing year
          <input class="mt-1" type="number" formControlName="year" min="1900" max="2100" step="1" [readOnly]="busy()" (change)="reload()" />
        </label>
        <button type="submit" class="secondary" [disabled]="loading() || busy()">View statements</button>
        <button type="button" class="secondary ml-auto" [disabled]="loading() || busy() || !page()?.total || !filtersMatch()" (click)="exportExcel()">{{ working() === 'excel' ? 'Exporting…' : 'Export to Excel' }}</button>
        <button type="button" class="primary" [disabled]="loading() || busy() || !page()?.total || !filtersMatch()" (click)="print()">{{ working() === 'print' ? 'Preparing PDF…' : 'Print estate statements' }}</button>
      </form>
      @if (optionsError()) { <p role="alert" class="mt-2 text-sm text-red-800">{{ optionsError() }} <button type="button" class="secondary" [disabled]="estatesLoading()" (click)="loadEstates()">Retry estates</button></p> }
      <p class="mt-2 text-xs text-slate-500">Uses each customer's current estate, including active and inactive customers with saved entries in the chosen billing year. Each customer starts on a new page in the PDF.</p>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Estate statement summaries">
      @if (page(); as p) {
        <div class="flex shrink-0 flex-wrap gap-x-5 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <strong>{{ p.estateName }} · {{ p.year }}</strong><span>Customers: {{ p.total | number }}</span><span>Entries: {{ p.totalEntries | number }}</span>
          <span>Amount: <strong>{{ p.totalAmount | number: '1.2-2' }}</strong></span><span>Paid: <strong>{{ p.totalPaid | number: '1.2-2' }}</strong></span>
        </div>
        @if (p.total > 500 || p.totalEntries > 5000) { <p class="shrink-0 px-3 py-2 text-sm text-amber-800">This estate exceeds the batch limit of 500 customers or 5,000 entries. Open individual statements below. A partial batch will not be printed.</p> }
      }
      <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading() || busy()" (more)="more()" />
      @if (error()) { <p role="alert" class="shrink-0 px-3 py-2 text-sm text-red-800">{{ error() }}</p> }
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" [attr.aria-busy]="loading()">
        <table class="w-full min-w-[760px] border-collapse text-sm">
          <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600"><tr>
            <th scope="col" class="px-3 py-2">House</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Account</th>
            <th scope="col" class="px-3 py-2 text-right">Entries</th><th scope="col" class="px-3 py-2 text-right">Amount</th><th scope="col" class="px-3 py-2 text-right">Paid</th><th scope="col" class="px-3 py-2">Statement</th>
          </tr></thead>
          <tbody>
            @for (item of items(); track item.account) {
              <tr class="border-t border-slate-100 hover:bg-blue-50" (dblclick)="show(item)">
                <td class="px-3 py-2">{{ item.houseNo || '-' }}</td><td class="px-3 py-2">{{ item.name }}</td><td class="px-3 py-2">{{ item.account }}</td>
                <td class="px-3 py-2 text-right tabular-nums">{{ item.total | number }}</td><td class="px-3 py-2 text-right tabular-nums">{{ item.totalAmount | number: '1.2-2' }}</td><td class="px-3 py-2 text-right tabular-nums">{{ item.totalPaid | number: '1.2-2' }}</td>
                <td class="px-3 py-1"><button type="button" class="row-action" (click)="show(item)" title="View customer statement" [attr.aria-label]="'View statement for ' + item.name"><app-icon name="view" class="h-4 w-4" /></button></td>
              </tr>
            } @empty {
              <tr><td colspan="7" class="p-8 text-center text-slate-500" role="status">{{ loading() ? 'Loading statements…' : error() ? 'Statements could not be loaded.' : page() ? 'No customers have saved statement entries for this estate and billing year.' : 'Choose an estate and billing year to view its statements.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <p class="shrink-0 border-t border-slate-200 px-3 py-2 text-xs text-slate-500">Totals cover all saved entries in this estate and billing year. See Billing for annual carried balances.</p>
    </section>
    <app-customer-statement-dialog [open]="shownAccount() !== null" [account]="shownAccount()" [initialYear]="shownYear()" (closed)="shownAccount.set(null)" />
    <app-pdf-preview-dialog [pdf]="pdf()" title="Estate statements" (closed)="pdf.set(null)" />`
})
export class EstateStatementsComponent implements OnInit, OnDestroy {
  private readonly statements = inject(StatementsService);
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  private readonly excelWriter = inject(StatementExcelService);
  readonly filters = new FormGroup({
    estateId: new FormControl<number | null>(null, [Validators.required, Validators.min(1)]),
    year: new FormControl<number | null>(businessYear(), [Validators.required, Validators.min(1900), Validators.max(2100), Validators.pattern(/^\d{4}$/)])
  });
  readonly estates = signal<Estate[]>([]);
  readonly estatesLoading = signal(false);
  readonly optionsError = signal('');
  readonly page = signal<EstateStatementPage | null>(null);
  readonly items = signal<CustomerStatementPage[]>([]);
  readonly loading = signal(false);
  readonly working = signal<'' | 'print' | 'excel'>('');
  readonly busy = computed(() => this.working() !== '');
  readonly error = signal('');
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly shownAccount = signal<string | null>(null);
  readonly shownYear = signal<number | null>(null);
  private request = 0;
  private printRequest = 0;
  private optionsRequest = 0;

  ngOnInit(): void { void this.loadEstates(); }
  ngOnDestroy(): void { ++this.request; ++this.printRequest; ++this.optionsRequest; }
  async loadEstates(): Promise<void> {
    const ticket = ++this.optionsRequest;
    this.estatesLoading.set(true); this.optionsError.set('');
    try { const estates = await this.billing.estateOptions(); if (ticket === this.optionsRequest) this.estates.set(estates); }
    catch (error) { if (ticket === this.optionsRequest) this.optionsError.set(this.message(error, 'Estates could not be loaded.')); }
    finally { if (ticket === this.optionsRequest) this.estatesLoading.set(false); }
  }
  pickEstate(id: number | null): void { this.filters.controls.estateId.setValue(id); void this.reload(); }
  reload(): Promise<void> { return this.fetch(0); }
  more(): void { if (!this.loading() && !this.busy() && this.filtersMatch()) void this.fetch(this.items().length); }
  filtersMatch(): boolean {
    const p = this.page();
    return this.filters.valid && !!p && p.estateId === this.filters.controls.estateId.value && p.year === this.filters.controls.year.value;
  }
  private async fetch(skip: number): Promise<void> {
    if (this.busy()) return;
    const ticket = ++this.request;
    if (skip === 0) { this.page.set(null); this.items.set([]); }
    this.error.set('');
    if (this.filters.invalid) { this.loading.set(false); this.error.set('Choose an estate and a billing year between 1900 and 2100.'); return; }
    const estate = this.filters.controls.estateId.value!, year = this.filters.controls.year.value!;
    this.loading.set(true);
    try {
      const page = await this.statements.estate(estate, year, skip);
      if (ticket !== this.request) return;
      const previous = this.page();
      if (skip > 0 && previous && (previous.total !== page.total || previous.totalEntries !== page.totalEntries || previous.totalAmount !== page.totalAmount || previous.totalPaid !== page.totalPaid)) {
        this.error.set('Statement totals changed while loading. View statements again to refresh.'); return;
      }
      this.page.set(page);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(item => !this.items().some(old => old.account === item.account))]);
    } catch (error) { if (ticket === this.request) this.error.set(this.message(error, 'Estate statements could not be loaded.')); }
    finally { if (ticket === this.request) this.loading.set(false); }
  }
  show(item: CustomerStatementPage): void { this.shownYear.set(item.year); this.shownAccount.set(item.account); }
  async print(): Promise<void> {
    const p = this.page(); if (!p?.total || !this.filtersMatch() || this.busy() || this.loading()) return;
    const ticket = ++this.printRequest;
    this.working.set('print'); this.error.set('');
    try {
      const [header, batch] = await Promise.all([this.billing.printHeader(), this.statements.estate(p.estateId, p.year, 0, true)]);
      if (!batch.complete || batch.items.length !== batch.total || batch.items.some(item => item.items.length !== item.total) || batch.items.reduce((sum, item) => sum + item.items.length, 0) !== batch.totalEntries)
        throw new Error('The complete batch was not returned. No partial PDF was produced.');
      const pdf = await this.renderer.renderTableReports(batch.items.map(item => statementReport(header, item)), `estate-statements-${batch.estateName}-${batch.year}`);
      if (ticket === this.printRequest) this.pdf.set(pdf);
    } catch (error) { if (ticket === this.printRequest) this.error.set(this.message(error, error instanceof Error ? error.message : 'The estate statements could not be printed.')); }
    finally { if (ticket === this.printRequest) this.working.set(''); }
  }
  async exportExcel(): Promise<void> {
    const p = this.page(); if (!p?.total || !this.filtersMatch() || this.busy() || this.loading()) return;
    const ticket = ++this.printRequest;
    this.working.set('excel'); this.error.set('');
    try {
      const [header, batch] = await Promise.all([this.billing.printHeader(), this.statements.estate(p.estateId, p.year, 0, true)]);
      const file = await this.excelWriter.render(estateStatementWorkbook(batch, header), `estate-statements-${batch.estateName}-${batch.year}`);
      if (ticket === this.printRequest && this.filtersMatch()) this.excelWriter.download(file);
    } catch (error) { if (ticket === this.printRequest) this.error.set(this.message(error, error instanceof Error ? error.message : 'The Excel file could not be created.')); }
    finally { if (ticket === this.printRequest) this.working.set(''); }
  }  private message(error: unknown, fallback: string): string { return error instanceof ApiError ? error.detail || error.message : fallback; }
}