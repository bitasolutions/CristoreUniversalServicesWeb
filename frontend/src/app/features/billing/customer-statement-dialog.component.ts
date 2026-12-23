import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, OnDestroy, output, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { businessYear } from '../../core/business-time';
import { DialogComponent } from '../../shared/dialog.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { BillingService } from './billing.service';
import { CustomerStatementLine, CustomerStatementPage, StatementsService } from './statements.service';
import { receiptDate, statementReport } from './statement-pdf';
import { StatementExcelService } from './statement-excel.service';
import { individualStatementWorkbook } from './statement-workbook';

@Component({
  selector: 'app-customer-statement-dialog',
  imports: [DialogComponent, DatePipe, DecimalPipe, RecordsPagerComponent, PdfPreviewDialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [extraWide]="true" title="Customer statement"
      [description]="page() ? page()!.name + ' · ' + page()!.account : account() || ''" (dismissed)="close()">
      <div class="mb-2 flex flex-wrap items-center gap-3">
        <label class="w-28 text-sm">Billing year
          <select class="mt-1" [value]="year()" [disabled]="loading() || busy()" (change)="changeYear(+$any($event.target).value)" data-dialog-initial-focus>
            @for (y of years(); track y) { <option [value]="y">{{ y }}</option> }
          </select>
        </label>
        <button type="button" class="secondary" [disabled]="loading() || busy()" (click)="reload()">Refresh</button>
        @if (page(); as p) {
          <p class="text-sm">Amount: <strong>{{ p.totalAmount | number: '1.2-2' }}</strong>
            <span class="mx-2 text-slate-300">|</span>Paid: <strong>{{ p.totalPaid | number: '1.2-2' }}</strong></p>
        }
      </div>
      <p class="mb-2 text-xs text-slate-500">Totals cover the saved entries for this billing year. See Billing for annual carried balances. Receipt dates retain the original provider text.</p>
      <div class="max-h-[50vh] overflow-auto rounded-md border border-slate-300" [attr.aria-busy]="loading()">
        <table class="w-full min-w-[1000px] border-collapse text-sm">
          <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600"><tr>
            <th scope="col" class="px-3 py-2">Posting date</th><th scope="col" class="px-3 py-2">Receipt date</th><th scope="col" class="px-3 py-2">Entry date</th>
            <th scope="col" class="px-3 py-2">Number</th><th scope="col" class="px-3 py-2">Reference</th><th scope="col" class="px-3 py-2">Comment</th>
            <th scope="col" class="px-3 py-2 text-right">Amount</th><th scope="col" class="px-3 py-2 text-right">Paid</th>
          </tr></thead>
          <tbody>
            @for (e of items(); track e.id) {
              <tr class="border-t border-slate-100" [class.bg-blue-50]="e.opening">
                <td class="whitespace-nowrap px-3 py-2">{{ e.date | date: 'dd MMM yyyy' }}</td>
                <td class="whitespace-nowrap px-3 py-2">{{ receiptDate(e) }}</td>
                <td class="whitespace-nowrap px-3 py-2">{{ e.entryDate ? (e.entryDate | date: 'dd MMM yyyy') : '-' }}</td>
                <td class="px-3 py-2">{{ e.number || '-' }}</td><td class="px-3 py-2">{{ e.memo || '-' }}</td><td class="px-3 py-2">{{ e.comment || '-' }}</td>
                <td class="px-3 py-2 text-right tabular-nums">{{ e.amount | number: '1.2-2' }}</td>
                <td class="px-3 py-2 text-right tabular-nums">{{ e.paid | number: '1.2-2' }}</td>
              </tr>
            } @empty {
              <tr><td colspan="8" class="p-6 text-center text-slate-500" role="status">{{ loading() ? 'Loading statement…' : error() ? 'Statement could not be loaded.' : 'No saved statement entries for this year.' }}</td></tr>
            }
          </tbody>
        </table>
      </div>
      <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading() || busy()" (more)="more()" />
      @if (error()) { <p role="alert" class="error-notice mt-2">{{ error() }}</p> }
      <div dialog-actions>
        <button type="button" class="secondary" [disabled]="busy() || loading() || !page()?.total" (click)="exportExcel()">{{ working() === 'excel' ? 'Exporting…' : 'Export to Excel' }}</button>
        <button type="button" class="secondary" [disabled]="busy() || loading() || !page()?.total" (click)="print()">{{ working() === 'print' ? 'Preparing…' : 'Print statement' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
      </div>
    </app-dialog>
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Customer statement ' + (account() || '') + ' · ' + year()" (closed)="pdf.set(null)" />`
})
export class CustomerStatementDialogComponent implements OnDestroy {
  private readonly statements = inject(StatementsService);
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  private readonly excelWriter = inject(StatementExcelService);
  readonly open = input(false);
  readonly account = input<string | null>(null);
  readonly initialYear = input<number | null>(null);
  readonly closed = output<void>();
  readonly year = signal(businessYear());
  readonly years = signal<number[]>([]);
  readonly page = signal<CustomerStatementPage | null>(null);
  readonly items = signal<CustomerStatementLine[]>([]);
  readonly loading = signal(false);
  readonly working = signal<'' | 'print' | 'excel'>('');
  readonly busy = computed(() => this.working() !== '');
  readonly error = signal('');
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly receiptDate = receiptDate;
  private request = 0;
  private printRequest = 0;

  constructor() {
    effect(() => {
      const opened = this.open(), account = this.account(), initial = this.initialYear();
      untracked(() => {
        ++this.request; ++this.printRequest;
        this.pdf.set(null); this.working.set(''); this.loading.set(false);
        this.page.set(null); this.items.set([]); this.error.set('');
        if (opened && account) { this.year.set(initial ?? businessYear()); void this.start(account); }
      });
    });
  }

  private async start(account: string): Promise<void> {
    const ticket = ++this.request;
    this.years.set([this.year()]); this.page.set(null); this.items.set([]); this.error.set(''); this.loading.set(true);
    try {
      const [years, page] = await Promise.all([this.statements.years(account), this.statements.get(account, this.year())]);
      if (ticket !== this.request) return;
      this.years.set([...new Set([businessYear(), this.year(), ...years])].sort((a, b) => b - a));
      this.page.set(page); this.items.set(page.items);
    } catch (error) { if (ticket === this.request) this.error.set(this.message(error, 'The statement could not be loaded.')); }
    finally { if (ticket === this.request) this.loading.set(false); }
  }

  changeYear(year: number): void { this.year.set(year); void this.reload(); }
  reload(): Promise<void> { const account = this.account(); return account ? this.start(account) : Promise.resolve(); }
  more(): void { if (!this.loading() && !this.busy()) void this.fetch(this.items().length); }
  private async fetch(skip: number): Promise<void> {
    const account = this.account(); if (!account) return;
    const ticket = ++this.request;
    if (skip === 0) { this.page.set(null); this.items.set([]); }
    this.loading.set(true); this.error.set('');
    try {
      const page = await this.statements.get(account, this.year(), skip);
      if (ticket !== this.request) return;
      const before = this.page();
      if (skip > 0 && before && (before.total !== page.total || before.totalAmount !== page.totalAmount || before.totalPaid !== page.totalPaid)) {
        this.error.set('The statement changed while loading. Refresh to load its latest entries.'); return;
      }
      this.page.set(page);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(e => !this.items().some(old => old.id === e.id))]);
    } catch (error) { if (ticket === this.request) this.error.set(this.message(error, 'The statement could not be loaded.')); }
    finally { if (ticket === this.request) this.loading.set(false); }
  }

  async print(): Promise<void> {
    const account = this.account(); if (!account || this.busy() || this.loading()) return;
    const ticket = ++this.printRequest, year = this.year();
    this.working.set('print'); this.error.set('');
    try {
      const [header, page] = await Promise.all([this.billing.printHeader(), this.statements.get(account, year, 0, true)]);
      if (page.items.length !== page.total) throw new Error('The complete statement was not returned. Refresh and try again.');
      const pdf = await this.renderer.renderTableReport(statementReport(header, page));
      if (ticket === this.printRequest && this.open()) this.pdf.set(pdf);
    } catch (error) { if (ticket === this.printRequest) this.error.set(this.message(error, error instanceof Error ? error.message : 'The statement could not be printed.')); }
    finally { if (ticket === this.printRequest) this.working.set(''); }
  }

  async exportExcel(): Promise<void> {
    const account = this.account(); if (!account || this.busy() || this.loading()) return;
    const ticket = ++this.printRequest, year = this.year();
    this.working.set('excel'); this.error.set('');
    try {
      const [header, page] = await Promise.all([this.billing.printHeader(), this.statements.get(account, year, 0, true)]);
      const file = await this.excelWriter.render(individualStatementWorkbook(page, header), `statement-${page.account}-${page.year}`);
      if (ticket === this.printRequest && this.open()) this.excelWriter.download(file);
    } catch (error) { if (ticket === this.printRequest) this.error.set(this.message(error, error instanceof Error ? error.message : 'The Excel file could not be created.')); }
    finally { if (ticket === this.printRequest) this.working.set(''); }
  }
  ngOnDestroy(): void { ++this.request; ++this.printRequest; }
  close(): void { ++this.request; ++this.printRequest; this.pdf.set(null); this.closed.emit(); }
  private message(error: unknown, fallback: string): string { return error instanceof ApiError ? error.detail || error.message : fallback; }
}