import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { businessYear } from '../../core/business-time';
import { DialogComponent } from '../../shared/dialog.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { regularReceiptPdf } from './billing-pdf';
import { BillingService, effectLabel, MONTH_NAMES, RegularPayment } from './billing.service';

/** M13 one regular payment: details, "What was updated" (every row added and value changed, before → after), and Reverse with a reason. */
@Component({
  selector: 'app-regular-payment-dialog', imports: [ReactiveFormsModule, DialogComponent, DecimalPipe, DatePipe, PdfPreviewDialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" (dismissed)="closed.emit()" [title]="payment() ? 'Payment ' + payment()!.number : 'Payment'"
      [description]="payment() ? payment()!.name + ' · ' + payment()!.account : ''">
      @if (justSaved()) { <p class="mb-3 rounded-md border border-green-200 bg-green-50 px-3 py-2 text-sm text-green-900" role="status">Payment saved.</p> }
      @if (payment(); as p) {
        <dl class="grid grid-cols-2 gap-2 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm sm:grid-cols-3">
          <div><dt class="text-xs text-slate-500">Date received</dt><dd class="font-semibold">{{ p.date | date: 'dd MMM yyyy' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Amount</dt><dd class="font-semibold tabular-nums">{{ p.amount | number: '1.2-2' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Paid for</dt><dd class="font-semibold">{{ monthNames[p.month - 1] }} {{ p.year }}</dd></div>
          <div><dt class="text-xs text-slate-500">Paid by</dt><dd>{{ p.mode }}@if (p.reference) { · {{ p.reference }}}</dd></div>
          <div><dt class="text-xs text-slate-500">Into account</dt><dd>{{ p.accountName }}</dd></div>
          <div><dt class="text-xs text-slate-500">Received by</dt><dd>{{ p.username }}</dd></div>
        </dl>
        @if (p.notes) { <p class="mt-2 text-sm"><span class="text-slate-500">Notes:</span> {{ p.notes }}</p> }
        @if (p.reversed) { <p class="mt-2 rounded-md border border-red-200 bg-red-50 px-3 py-2 text-sm" role="note">Reversed by {{ p.reversedBy }}: {{ p.reverseReason }}</p> }
        <h3 class="mt-3 text-sm font-semibold">What was updated</h3>
        <div class="mt-1 max-h-64 overflow-auto rounded-md border border-slate-300">
          <table class="w-full min-w-[560px] border-collapse text-sm">
            <thead class="sticky top-0 bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="px-3 py-2">Record</th><th scope="col" class="w-20 px-3 py-2">Row</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Before</th><th scope="col" class="w-28 px-3 py-2 text-right">After</th></tr>
            </thead>
            <tbody>
              @for (e of p.effects; track $index) {
                <tr class="border-t border-slate-100" [class.bg-red-50]="e.reversal">
                  <td class="px-3 py-1.5">@if (e.reversal) { <span class="mr-1 rounded bg-red-100 px-1 text-xs text-red-800">Reversal</span> }{{ label(e) }}</td>
                  <td class="px-3 py-1.5 tabular-nums">#{{ e.rowId }}</td>
                  <td class="px-3 py-1.5 text-right tabular-nums">{{ e.before === null ? '-' : (e.before | number: '1.2-2') }}</td>
                  <td class="px-3 py-1.5 text-right tabular-nums">{{ e.after === null ? '-' : (e.after | number: '1.2-2') }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        @if (reversing()) {
          <form class="mt-3 grid gap-2 rounded-md border border-red-200 bg-red-50 p-3" [formGroup]="reverseForm" (ngSubmit)="confirmReverse()" novalidate>
            <label class="text-sm">Why is this payment being reversed?<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" formControlName="reason" maxlength="150" autocomplete="off" />
            </label>
            <p class="text-xs text-slate-600">Opposite entries are added: the month total, any later brought-forward and {{ p.accountName }} go back. Nothing is deleted.</p>
            <div class="flex gap-2">
              <button type="submit" class="confirm-button" [disabled]="busy()">{{ busy() ? 'Reversing…' : 'Reverse payment' }}</button>
              <button type="button" class="secondary" [disabled]="busy()" (click)="reversing.set(false)">Keep payment</button>
            </div>
          </form>
        }
      } @else if (busy()) { <p class="p-6 text-center text-sm text-slate-500" role="status">Loading…</p> }
      @if (error()) { <p role="alert" class="error-notice mt-3">{{ error() }}</p> }
      <div dialog-actions>
        @if (payment(); as p) {
          <button type="button" class="secondary" [disabled]="busy() || printing()" (click)="print()">{{ printing() ? 'Preparing…' : 'Print receipt' }}</button>
          @if (canReverse() && !p.reversed && !reversing()) { <button type="button" class="secondary" [disabled]="busy()" (click)="startReverse()">Reverse payment</button> }
        }
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="closed.emit()" data-dialog-initial-focus>Close</button>
      </div>
    </app-dialog>
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Receipt ' + (payment()?.number ?? '')" (closed)="pdf.set(null)" />`
})
export class RegularPaymentDialogComponent {
  private readonly billing = inject(BillingService);
  private readonly auth = inject(AuthService);
  private readonly renderer = inject(PdfRendererService);
  readonly monthNames = MONTH_NAMES;
  readonly printing = signal(false);
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly open = input(false);
  readonly paymentId = input<number | null>(null);
  readonly justSaved = input(false);
  readonly changed = output<RegularPayment>();
  readonly closed = output<void>();
  readonly canReverse = computed(() => this.auth.can('billing.payments') && this.auth.can('billing.reverse') && (this.payment()?.year ?? 0) >= businessYear());
  readonly payment = signal<RegularPayment | null>(null);
  readonly busy = signal(false);
  readonly reversing = signal(false);
  readonly error = signal('');
  readonly label = effectLabel;
  readonly reverseForm = new FormGroup({ reason: new FormControl('', { nonNullable: true }) });

  constructor() {
    effect(() => { if (this.open()) { const id = this.paymentId(); untracked(() => void this.load(id)); } });
  }

  private async load(id: number | null): Promise<void> {
    this.payment.set(null); this.error.set(''); this.reversing.set(false);
    if (id === null) return;
    this.busy.set(true);
    try { this.payment.set(await this.billing.payment(id)); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The payment could not be loaded.'); }
    finally { this.busy.set(false); }
  }

  async print(): Promise<void> {
    const p = this.payment(); if (!p || this.printing()) return;
    this.printing.set(true); this.error.set('');
    try { this.pdf.set(await this.renderer.renderDocument(regularReceiptPdf(await this.billing.printHeader(), p))); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The receipt PDF could not be created.'); }
    finally { this.printing.set(false); }
  }

  startReverse(): void { this.reverseForm.reset({ reason: '' }); this.error.set(''); this.reversing.set(true); }
  async confirmReverse(): Promise<void> {
    const p = this.payment(); if (!p || this.busy()) return;
    const reason = this.reverseForm.controls.reason.value.trim();
    if (!reason) { this.error.set('Enter why the payment is being reversed.'); return; }
    this.busy.set(true); this.error.set('');
    try { const reversed = await this.billing.reverse(p.id, reason); this.payment.set(reversed); this.reversing.set(false); this.changed.emit(reversed); }
    catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.detail || failure?.message || 'The payment could not be reversed.');
    } finally { this.busy.set(false); }
  }
}
