import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { customerPaymentsReport, entryAmount } from './billing-pdf';
import { BillingMonthlyRow, BillingService, MONTHS, PaymentEntry, PaymentEntryFilter, PaymentEntryPage } from './billing.service';
import { MonthEditViewDialogComponent } from './month-edit-view-dialog.component';
import { RegularPaymentDialogComponent } from './regular-payment-dialog.component';

const PAGE = 15;
/** The server returns at most 100 a request; printing pages through them up to this many. */
const PRINT_LIMIT = 5000;
const key = (e: PaymentEntry) => e.kind + e.id;

/**
 * M13 one customer's payment history (from month by month), newest first: received payments and months set directly (a month
 * changed by double-click is how a desk payment is often recorded). Open a payment for its receipt and Reverse; open a month change
 * for its slip. Print lists them all.
 */
@Component({
  selector: 'app-customer-payments-dialog',
  imports: [DialogComponent, DecimalPipe, DatePipe, RecordsPagerComponent, RegularPaymentDialogComponent, MonthEditViewDialogComponent, PdfPreviewDialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="loading() && items().length === 0" [wide]="true" (dismissed)="closed.emit()" title="Payment history"
      [description]="customer() ? customer()!.name + ' · ' + customer()!.account + (customer()!.houseNo ? ' · House ' + customer()!.houseNo : '') : ''">
      @if (page(); as p) {
        <p class="mb-2 text-sm">Entries: <strong class="tabular-nums">{{ p.total | number }}</strong>
          <span class="mx-2 text-slate-300">|</span>Total received: <strong class="tabular-nums">{{ p.totalAmount | number: '1.0-0' }}</strong>
          <span class="ml-2 text-xs text-slate-500">(payments and month changes; reversed payments not counted)</span></p>
      }
      <div class="max-h-[55vh] overflow-auto rounded-md border border-slate-300">
        <table class="w-full min-w-[720px] border-collapse text-sm">
          <thead class="sticky top-0 bg-slate-100 text-left text-xs font-semibold text-slate-600">
            <tr>
              <th scope="col" class="px-3 py-2">Date</th><th scope="col" class="px-3 py-2">Receipt no</th><th scope="col" class="px-3 py-2">Paid for</th>
              <th scope="col" class="px-3 py-2">Mode</th><th scope="col" class="px-3 py-2 text-right">Amount</th><th scope="col" class="px-3 py-2">Entry</th>
              <th scope="col" class="px-3 py-2">By</th><th scope="col" class="px-3 py-2"><span class="sr-only">Open</span></th>
            </tr>
          </thead>
          <tbody>
            @for (e of items(); track key(e)) {
              <tr class="cursor-pointer border-t border-slate-100 hover:bg-slate-50" [class.text-slate-400]="e.reversed" (dblclick)="show(e)">
                <td class="px-3 py-1.5 whitespace-nowrap">{{ e.date | date: 'dd MMM yyyy' }}</td>
                <td class="px-3 py-1.5 tabular-nums">{{ e.number }}</td>
                <td class="px-3 py-1.5">{{ months[e.month - 1] }} {{ e.year }}</td>
                <td class="px-3 py-1.5">{{ e.mode }}@if (e.reference) { <span class="text-xs text-slate-500"> · {{ e.reference }}</span> }</td>
                <td class="px-3 py-1.5 text-right tabular-nums" [class.line-through]="e.reversed" [class.text-green-800]="e.kind === 'Edit' && e.amount >= 0"
                  [class.text-amber-800]="e.kind === 'Edit' && e.amount < 0">{{ amount(e) }}</td>
                <td class="px-3 py-1.5">
                  @if (e.reversed) { <span class="text-xs font-semibold text-red-700">Reversed</span> }
                  @else if (e.kind === 'Edit') { <span class="text-blue-800" [title]="e.note ?? ''">Month set {{ (e.before ?? 0) | number: '1.0-0' }} → {{ (e.after ?? 0) | number: '1.0-0' }}</span> }
                  @else { Payment }
                </td>
                <td class="px-3 py-1.5">{{ e.username }}</td>
                <td class="px-3 py-1.5 text-right"><button type="button" class="secondary !px-2 !py-1 text-xs" (click)="show(e)">View / print</button></td>
              </tr>
            } @empty {
              @if (!loading() && !error()) { <tr><td colspan="8" class="px-3 py-6 text-center text-slate-500">No payments recorded for this customer.</td></tr> }
            }
          </tbody>
        </table>
      </div>
      <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading()" (more)="more()" />
      @if (error()) { <p role="alert" class="error-notice mt-3">{{ error() }}</p> }
      <div dialog-actions>
        <button type="button" class="secondary" [disabled]="printing() || !page()?.total" (click)="print()">{{ printing() ? 'Preparing…' : 'Print list' }}</button>
        <button type="button" class="cancel-button" (click)="closed.emit()" data-dialog-initial-focus>Close</button>
      </div>
    </app-dialog>
    <app-regular-payment-dialog [open]="paymentId() !== null" [paymentId]="paymentId()" (changed)="changed.emit(); reload()" (closed)="paymentId.set(null)" />
    <app-month-edit-view-dialog [open]="editId() !== null" [editId]="editId()" (closed)="editId.set(null)" />
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Payment history ' + (customer()?.account ?? '')" (closed)="pdf.set(null)" />`
})
export class CustomerPaymentsDialogComponent {
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  readonly open = input(false);
  readonly customer = input<BillingMonthlyRow | null>(null);
  /** A payment was reversed from here: the month by month figures changed. */
  readonly changed = output<void>();
  readonly closed = output<void>();
  readonly months = MONTHS;
  readonly key = key;
  readonly amount = entryAmount;
  readonly page = signal<PaymentEntryPage | null>(null);
  readonly items = signal<PaymentEntry[]>([]);
  readonly loading = signal(false);
  readonly printing = signal(false);
  readonly error = signal('');
  readonly paymentId = signal<number | null>(null);
  readonly editId = signal<number | null>(null);
  readonly pdf = signal<RenderedPdf | null>(null);
  private request = 0;

  constructor() {
    effect(() => {
      if (this.open()) { this.customer(); untracked(() => { this.paymentId.set(null); this.editId.set(null); this.pdf.set(null); void this.reload(); }); }
    });
  }

  show(e: PaymentEntry): void { if (e.kind === 'Edit') this.editId.set(e.id); else this.paymentId.set(e.id); }
  reload(): Promise<void> { return this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private filter(): PaymentEntryFilter { return { search: '', from: '', to: '', mode: '', kind: '', account: this.customer()?.account ?? '' }; }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    if (skip === 0) { this.items.set([]); this.page.set(null); }
    this.error.set('');
    if (!this.customer()) return;
    this.loading.set(true);
    try {
      const page = await this.billing.entries(this.filter(), skip, PAGE);
      if (ticket !== this.request) return;
      this.page.set(page);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => key(x) === key(i)))]);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The payments could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  async print(): Promise<void> {
    const customer = this.customer(); if (!customer || this.printing()) return;
    this.printing.set(true); this.error.set('');
    try {
      const header = await this.billing.printHeader();
      const first = await this.billing.entries(this.filter(), 0, 100);
      const items = [...first.items];
      while (items.length < first.total && items.length < PRINT_LIMIT) {
        const next = await this.billing.entries(this.filter(), items.length, 100);
        if (next.items.length === 0) break;
        items.push(...next.items);
      }
      this.pdf.set(await this.renderer.renderTableReport(customerPaymentsReport(header, customer, { ...first, items })));
    } catch (error) { this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The list could not be printed.'); }
    finally { this.printing.set(false); }
  }
}
