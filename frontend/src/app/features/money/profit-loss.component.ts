import { DecimalPipe } from '@angular/common';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ApiError } from '../../api';
import { businessDate } from '../../core/business-time';
import { IconComponent } from '../../shared/icon.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { BillingService } from '../billing/billing.service';
import { StatementExcelService } from '../billing/statement-excel.service';
import { MoneyService, ProfitLossReport } from './money.service';
import { profitLabel, profitLossFileName, profitLossPdf, profitLossWorkbook } from './profit-loss-report';

/** M27 Accounts › Profit & Loss: money received less expenses for the dates (default: this month to today, EAT). Read-only. */
@Component({
  selector: 'app-profit-loss', imports: [DecimalPipe, IconComponent, PdfPreviewDialogComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-end gap-2 px-4 pt-4 pb-3">
      <h1 class="mr-4 flex min-w-0 items-center gap-2 self-center text-lg font-semibold"><app-icon name="bank" class="h-6 w-6 text-blue-700" />Profit &amp; Loss</h1>
      <label class="w-36 text-xs">From<input class="mt-0.5" type="date" [value]="from()" [max]="to() || today" (change)="from.set($any($event.target).value); reload()" /></label>
      <label class="w-36 text-xs">To<input class="mt-0.5" type="date" [value]="to()" [min]="from()" [max]="today" (change)="to.set($any($event.target).value); reload()" /></label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
      <span class="flex-1"></span>
      <button type="button" class="secondary" [disabled]="!ready() || !!working()" (click)="output('excel')">{{ working() === 'excel' ? 'Exporting…' : 'Excel' }}</button>
      <button type="button" class="primary" [disabled]="!ready() || !!working()" (click)="output('print')">{{ working() === 'print' ? 'Preparing…' : 'Print' }}</button>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Profit and loss">
      @if (outputError()) { <p class="shrink-0 border-b border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800" role="alert">{{ outputError() }}</p> }
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Profit and loss statement">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && !report()) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading profit and loss…</p>
        } @else if (report(); as r) {
          <table class="mx-auto my-4 w-full max-w-2xl border-collapse text-sm">
            <tbody>
              <tr><th scope="rowgroup" colspan="2" class="bg-slate-100 px-3 py-2 text-left text-xs font-semibold uppercase tracking-wide text-slate-600">Income (money received)</th></tr>
              @for (l of r.income; track l.label) {
                <tr class="border-t border-slate-100"><td class="px-3 py-2">{{ l.label }}</td><td class="w-40 px-3 py-2 text-right tabular-nums" [class.text-red-700]="l.amount < 0">{{ l.amount | number: '1.2-2' }}</td></tr>
              }
              <tr class="border-t border-slate-300 font-semibold"><td class="px-3 py-2">Total income</td><td class="px-3 py-2 text-right tabular-nums">{{ r.totalIncome | number: '1.2-2' }}</td></tr>
              <tr><th scope="rowgroup" colspan="2" class="bg-slate-100 px-3 py-2 text-left text-xs font-semibold uppercase tracking-wide text-slate-600">Expenses (by type)</th></tr>
              @for (l of r.expenses; track l.label) {
                <tr class="border-t border-slate-100"><td class="px-3 py-2">{{ l.label }}</td><td class="w-40 px-3 py-2 text-right tabular-nums">{{ l.amount | number: '1.2-2' }}</td></tr>
              } @empty {
                <tr class="border-t border-slate-100"><td class="px-3 py-2 text-slate-500" colspan="2">No expenses in these dates.</td></tr>
              }
              <tr class="border-t border-slate-300 font-semibold"><td class="px-3 py-2">Total expenses</td><td class="px-3 py-2 text-right tabular-nums">{{ r.totalExpenses | number: '1.2-2' }}</td></tr>
              <tr class="border-t-2 border-slate-400 text-base font-bold" [class.text-red-700]="r.profit < 0" [class.text-emerald-800]="r.profit >= 0">
                <td class="px-3 py-3">{{ label(r) }}</td><td class="px-3 py-3 text-right tabular-nums">{{ r.profit | number: '1.2-2' }}</td>
              </tr>
            </tbody>
          </table>
          <p class="mx-auto mb-4 max-w-2xl px-3 text-xs text-slate-500">Income is money received into the accounts, as on the Income screen. Expenses are every expense dated in the range, paid or saved as a bill.</p>
        }
      </div>
    </section>
    <app-pdf-preview-dialog [pdf]="pdf()" title="Profit & Loss" (closed)="pdf.set(null)" />
  `
})
export class ProfitLossComponent implements OnInit {
  private readonly money = inject(MoneyService);
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  private readonly excel = inject(StatementExcelService);
  readonly today = businessDate();
  readonly from = signal(`${this.today.slice(0, 8)}01`);
  readonly to = signal(this.today);
  readonly report = signal<ProfitLossReport | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly outputError = signal('');
  readonly working = signal<'' | 'print' | 'excel'>('');
  readonly pdf = signal<RenderedPdf | null>(null);
  private request = 0;

  ngOnInit(): void { void this.reload(); }
  label(r: ProfitLossReport): string { return profitLabel(r); }
  /** Print/Excel only for the report on screen, never while new dates are loading. */
  ready(): boolean { return !!this.report() && !this.loading() && !this.error(); }

  async reload(): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set(''); this.outputError.set(''); this.report.set(null);
    try {
      const report = await this.money.profitLoss(this.from(), this.to());
      if (ticket === this.request) this.report.set(report);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The profit and loss could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  async output(kind: 'print' | 'excel'): Promise<void> {
    const report = this.report();
    if (!report || this.working() || !this.ready()) return;
    this.working.set(kind); this.outputError.set('');
    try {
      const header = await this.billing.printHeader();
      if (kind === 'print') this.pdf.set(await this.renderer.renderTableReport(profitLossPdf(header, report)));
      else this.excel.download(await this.excel.render(profitLossWorkbook(report, header), profitLossFileName(report)));
    } catch (error) {
      this.outputError.set(error instanceof ApiError ? (error.detail || error.message) : error instanceof Error ? error.message : 'The report could not be produced.');
    } finally { this.working.set(''); }
  }
}
