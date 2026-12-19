import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, MpesaPayment } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { MpesaService } from './mpesa.service';

/** Desktop SoftDeleteMessage: moves an unmatched payment to the deleted list. Owner rule: a reason is required (audited). */
@Component({
  selector: 'app-mpesa-delete-dialog', imports: [ReactiveFormsModule, DialogComponent, DatePipe, DecimalPipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" kind="alertdialog" title="Delete M-Pesa payment"
      description="The payment moves to the deleted M-Pesa list. It was never posted to a customer, so no statement changes.">
      @if (payment(); as p) {
        <form id="mpesa-delete-form" (submit)="$event.preventDefault(); confirm()" class="grid gap-3" novalidate>
          <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 rounded-md bg-slate-50 p-3 text-sm">
            <dt class="text-slate-500">Trx number</dt><dd class="font-semibold">{{ p.transactionNumber }}</dd>
            <dt class="text-slate-500">Customer</dt><dd>{{ p.customerName || '-' }}</dd>
            <dt class="text-slate-500">Amount</dt><dd class="tabular-nums">{{ p.amount === null ? '-' : (p.amount | number: '1.2-2') }}</dd>
            <dt class="text-slate-500">Entry date</dt><dd>{{ p.entryDate ? (p.entryDate | date: 'dd MMM yyyy') : '-' }}</dd>
          </dl>
          <label>Reason<span class="text-red-600" aria-hidden="true"> *</span>
            <textarea class="mt-1 h-20 resize-none" [formControl]="reason" maxlength="500" required aria-required="true"
              [attr.aria-invalid]="reason.invalid && submitted()" data-dialog-initial-focus></textarea>
          </label>
          @if (submitted() && reason.invalid) { <p class="field-error" role="alert">Enter the reason for deleting this payment.</p> }
          @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
        </form>
      }
      <div dialog-actions>
        <button type="submit" form="mpesa-delete-form" class="primary" [disabled]="busy()">{{ busy() ? 'Deleting…' : 'Delete' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Cancel</button>
      </div>
    </app-dialog>`
})
export class MpesaDeleteDialogComponent {
  private readonly mpesa = inject(MpesaService);
  readonly open = input(false);
  readonly payment = input<MpesaPayment | null>(null);
  readonly deleted = output<MpesaPayment>();
  readonly closed = output<void>();
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly reason = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(/\S/), Validators.maxLength(500)] });

  constructor() {
    effect(() => { if (this.open()) { this.reason.reset(''); this.submitted.set(false); this.error.set(''); } });
  }

  async confirm(): Promise<void> {
    const p = this.payment();
    if (!p || this.busy()) return;
    this.submitted.set(true); this.error.set('');
    if (this.reason.invalid) return;
    this.busy.set(true);
    try {
      await this.mpesa.deletePayment(p.id, this.reason.value.trim());
      this.deleted.emit(p); this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 404 ? 'This payment no longer exists. Refresh the list.' : failure?.detail || failure?.message || 'The payment could not be deleted.');
    } finally { this.busy.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
