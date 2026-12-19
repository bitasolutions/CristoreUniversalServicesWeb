import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogComponent } from '../../shared/dialog.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { receiptPdf } from './invoice-pdf';
import { InvoicesService, Receipt } from './invoices.service';

/** M12 payment received: details, the invoices it paid, Print / Download, and Reverse with a reason (payments are never edited). */
@Component({
  selector: 'app-receipt-dialog', imports: [ReactiveFormsModule, DialogComponent, PdfPreviewDialogComponent, DecimalPipe, DatePipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="closed.emit()" [title]="receipt() ? 'Receipt ' + receipt()!.number : 'Receipt'"
      [description]="receipt() ? receipt()!.customerName + ' · ' + receipt()!.customerAccount : ''">
      @if (justSaved()) { <p class="mb-3 rounded-md border border-green-200 bg-green-50 px-3 py-2 text-sm text-green-900" role="status">Payment saved. You can print the receipt now.</p> }
      @if (receipt(); as r) {
        <dl class="grid grid-cols-2 gap-2 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm">
          <div><dt class="text-xs text-slate-500">Date</dt><dd class="font-semibold">{{ r.date | date: 'dd MMM yyyy' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Amount</dt><dd class="font-semibold tabular-nums">{{ r.amount | number: '1.2-2' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Paid by</dt><dd>{{ r.mode }}@if (r.reference) { · {{ r.reference }}}</dd></div>
          <div><dt class="text-xs text-slate-500">Into account</dt><dd>{{ r.accountName }}</dd></div>
          <div><dt class="text-xs text-slate-500">Received by</dt><dd>{{ r.username }}</dd></div>
          <div><dt class="text-xs text-slate-500">Status</dt><dd>@if (r.reversed) { <span class="rounded bg-red-50 px-1.5 py-0.5 text-xs font-semibold text-red-800">Reversed</span> } @else { Received }</dd></div>
        </dl>
        @if (r.notes) { <p class="mt-2 text-sm"><span class="text-slate-500">Notes:</span> {{ r.notes }}</p> }
        @if (r.reversed && r.reverseReason) { <p class="mt-2 rounded-md border border-red-200 bg-red-50 px-3 py-2 text-sm" role="note">Reversed: {{ r.reverseReason }}</p> }
        <table class="mt-3 w-full border-collapse text-sm">
          <thead class="bg-slate-100 text-left text-xs font-semibold text-slate-600"><tr><th scope="col" class="px-3 py-2">Invoice</th><th scope="col" class="px-3 py-2 text-right">Amount applied</th></tr></thead>
          <tbody>
            @for (a of r.allocations; track a.invoiceId) {
              <tr class="border-t border-slate-100"><td class="px-3 py-2">{{ a.invoiceNumber }}</td><td class="px-3 py-2 text-right tabular-nums">{{ a.amount | number: '1.2-2' }}</td></tr>
            }
          </tbody>
        </table>
        @if (reversing()) {
          <form class="mt-3 grid gap-2 rounded-md border border-red-200 bg-red-50 p-3" (ngSubmit)="confirmReverse()" novalidate>
            <label class="text-sm">Why is this payment being reversed?<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" [formControl]="reason" maxlength="150" autocomplete="off" />
            </label>
            <p class="text-xs text-slate-600">The invoices it paid become unpaid again and the money is taken out of {{ r.accountName }}.</p>
            <div class="flex gap-2">
              <button type="submit" class="confirm-button" [disabled]="busy()">{{ busy() ? 'Reversing…' : 'Reverse payment' }}</button>
              <button type="button" class="secondary" [disabled]="busy()" (click)="reversing.set(false)">Keep payment</button>
            </div>
          </form>
        }
      } @else if (busy()) { <p class="p-6 text-center text-sm text-slate-500" role="status">Loading…</p> }
      @if (error()) { <p role="alert" class="error-notice mt-3">{{ error() }}</p> }
      <div dialog-actions>
        @if (receipt(); as r) {
          <button type="button" class="primary" [disabled]="busy() || printing()" (click)="print()" data-dialog-initial-focus>{{ printing() ? 'Preparing…' : 'Print / Download' }}</button>
          @if (canReverse() && !r.reversed && !reversing()) { <button type="button" class="secondary" [disabled]="busy()" (click)="startReverse()">Reverse payment</button> }
        }
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="closed.emit()">Close</button>
      </div>
    </app-dialog>
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Receipt ' + (receipt()?.number ?? '')" (closed)="pdf.set(null)" />`
})
export class ReceiptDialogComponent {
  private readonly invoices = inject(InvoicesService);
  private readonly auth = inject(AuthService);
  private readonly renderer = inject(PdfRendererService);
  readonly open = input(false);
  readonly receiptId = input<number | null>(null);
  /** Shows the "Payment saved" note when opened right after receiving a payment. */
  readonly justSaved = input(false);
  readonly changed = output<Receipt>();
  readonly closed = output<void>();
  readonly canReverse = computed(() => this.auth.can('payments.receive'));
  readonly receipt = signal<Receipt | null>(null);
  readonly busy = signal(false);
  readonly printing = signal(false);
  readonly reversing = signal(false);
  readonly error = signal('');
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly reason = new FormControl('', { nonNullable: true });

  constructor() {
    effect(() => { if (this.open()) { const id = this.receiptId(); untracked(() => void this.load(id)); } });
  }

  private async load(id: number | null): Promise<void> {
    this.receipt.set(null); this.error.set(''); this.reversing.set(false); this.pdf.set(null);
    if (id === null) return;
    this.busy.set(true);
    try { this.receipt.set(await this.invoices.receipt(id)); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The receipt could not be loaded.'); }
    finally { this.busy.set(false); }
  }

  startReverse(): void { this.reason.reset(''); this.error.set(''); this.reversing.set(true); }
  async confirmReverse(): Promise<void> {
    const r = this.receipt(); if (!r || this.busy()) return;
    const reason = this.reason.value.trim();
    if (!reason) { this.error.set('Enter why the payment is being reversed.'); return; }
    this.busy.set(true); this.error.set('');
    try { const reversed = await this.invoices.reverse(r.id, r.version, reason); this.receipt.set(reversed); this.reversing.set(false); this.changed.emit(reversed); }
    catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 409 ? 'This payment changed since you opened it. Close and open it again.'
        : failure?.detail || failure?.message || 'The payment could not be reversed.');
    } finally { this.busy.set(false); }
  }

  async print(): Promise<void> {
    const r = this.receipt(); if (!r || this.printing()) return;
    this.printing.set(true); this.error.set('');
    try { this.pdf.set(await this.renderer.renderDocument(receiptPdf(await this.invoices.receiptPrint(r.id)))); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The receipt PDF could not be created.'); }
    finally { this.printing.set(false); }
  }
}
