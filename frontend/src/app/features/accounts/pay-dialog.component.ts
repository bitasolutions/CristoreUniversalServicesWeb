import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { paymentFields } from '../money/money.service';
import { PaymentModeFieldsComponent } from '../money/payment-mode-fields.component';
import { AccountsService, dateOnly, Expense, isoDate } from './accounts.service';

/** M11 Pay expense: pays a bill in full (default) or in part, never more than its balance. */
@Component({
  selector: 'app-pay-dialog', imports: [ReactiveFormsModule, DialogComponent, DecimalPipe, DatePipe, PaymentModeFieldsComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="cancel()" title="Pay expense"
      [description]="bill() ? (bill()!.supplierName || 'No supplier') + ' · ' + (bill()!.typeName || '-') + ' · ' + (bill()!.date | date: 'dd MMM yyyy') : ''">
      @if (bill(); as b) {
        <dl class="mb-3 grid grid-cols-3 gap-2 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm">
          <div><dt class="text-xs text-slate-500">Bill</dt><dd class="font-semibold tabular-nums">{{ b.amount | number: '1.2-2' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Paid</dt><dd class="font-semibold tabular-nums">{{ b.paid | number: '1.2-2' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Balance</dt><dd class="font-semibold tabular-nums text-red-700">{{ b.balance | number: '1.2-2' }}</dd></div>
        </dl>
      }
      <form id="pay-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        <label>Amount paid<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="number" inputmode="decimal" step="0.01" min="0.01" [max]="bill()?.balance ?? null" formControlName="amount"
            [attr.aria-invalid]="invalid('amount')" data-dialog-initial-focus />
        </label>
        <label>Date paid<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="date" formControlName="date" [min]="minDate()" [max]="today" [attr.aria-invalid]="invalid('date')" />
        </label>
        <app-payment-mode-fields [form]="form.controls.payment" [amount]="amount()" direction="out" [showErrors]="submitted()" [active]="open()" />
        @if (submitted() && form.invalid) { <p class="field-error sm:col-span-2" role="alert">{{ problem() }}</p> }
        @if (error()) { <p role="alert" class="error-notice sm:col-span-2">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        <button type="submit" form="pay-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save payment' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class PayDialogComponent {
  private readonly accounts = inject(AccountsService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly expense = input<Expense | null>(null);
  readonly saved = output<Expense>();
  readonly closed = output<void>();
  readonly amount = signal<number | null>(null);
  readonly today = isoDate();
  readonly bill = signal<Expense | null>(null);
  readonly minDate = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly submitted = signal(false);
  readonly form = new FormGroup({
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(0.01)]),
    date: new FormControl(isoDate(), { nonNullable: true, validators: [Validators.required] }),
    payment: paymentFields()
  });

  constructor() {
    effect(() => { if (this.open()) { const e = this.expense(); untracked(() => this.load(e)); } });
    this.form.controls.amount.valueChanges.subscribe(v => this.amount.set(v));
  }

  problem(): string {
    const c = this.form.controls;
    if (c.amount.invalid || c.date.invalid) return 'Enter an amount up to the balance and the date paid.';
    if (c.payment.controls.accountId.invalid) return 'Choose the bank account it was paid from.';
    if (c.payment.controls.reference.invalid) return c.payment.controls.paymentMode.value === 'M-Pesa' ? 'Enter the M-Pesa code.' : 'Enter the bank reference.';
    return 'Correct the highlighted entries.';
  }

  invalid(name: 'amount' | 'date'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }

  private load(e: Expense | null): void {
    this.bill.set(e); this.minDate.set(dateOnly(e?.date ?? null));
    this.form.controls.amount.setValidators([Validators.required, Validators.min(0.01), Validators.max(e?.balance ?? 0)]);
    this.form.reset({ amount: e?.balance ?? null, date: isoDate(), payment: { paymentMode: 'Cash', accountId: null, reference: '' } });
    this.amount.set(this.form.controls.amount.value);
    this.submitted.set(false); this.error.set('');
  }

  async save(): Promise<void> {
    const b = this.bill(); if (!b || this.busy()) return;
    this.submitted.set(true); this.error.set('');
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    if (Math.round(v.amount! * 100) / 100 !== v.amount) { this.error.set('Amount: at most two decimal places.'); return; }
    this.busy.set(true);
    try {
      this.saved.emit(await this.accounts.pay(b.id, b.version, v.amount!, v.date, v.payment.paymentMode, v.payment.reference.trim().toUpperCase() || null,
        v.payment.paymentMode === 'Bank transfer' ? v.payment.accountId : null));
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 409 ? 'This bill changed since you opened it. Close, refresh the list and try again.'
        : failure?.detail || failure?.message || 'The payment could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard payment?', 'The payment has not been saved.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
