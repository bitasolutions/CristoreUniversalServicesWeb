import { DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { businessDate } from '../../core/business-time';
import { paymentFields } from '../money/money.service';
import { PaymentModeFieldsComponent } from '../money/payment-mode-fields.component';
import { BillingMonthlyRow, BillingService, MONTH_NAMES, RegularMonthEdit } from './billing.service';

/** The month being edited: the grid row and the month number (1-12). */
export interface MonthEditTarget { row: BillingMonthlyRow; year: number; month: number }

/**
 * M13 set one month's amount directly (desktop: typing in the GeneralList cell), billing.edit only. The difference is kept:
 * a rise is income into the chosen account, a drop a correction out of it; a reason is required and the server keeps
 * before, after, who and when. "expected" (the amount shown) stops a change over someone else's newer payment.
 */
@Component({
  selector: 'app-month-edit-dialog', imports: [ReactiveFormsModule, DialogComponent, PaymentModeFieldsComponent, DecimalPipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" (dismissed)="cancel()" [title]="target() ? 'Change ' + monthName() + ' ' + target()!.year : 'Change month'"
      [description]="target() ? target()!.row.name + ' · ' + target()!.row.account + (target()!.row.houseNo ? ' · House ' + target()!.row.houseNo : '') : ''">
      @if (target(); as t) {
        <form id="month-edit-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
          <div><span class="block text-sm font-medium">Amount now</span>
            <p class="mt-1 rounded-md border border-slate-200 bg-slate-50 px-3 py-2 text-sm font-semibold tabular-nums">{{ current() | number: '1.0-0' }}</p>
          </div>
          <label>New amount (whole shillings)<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" type="number" inputmode="numeric" step="1" min="0" formControlName="amount" data-dialog-initial-focus
              [attr.aria-invalid]="submitted() && form.controls.amount.invalid" />
          </label>
          @if (difference() !== 0) {
            <p class="rounded-md border px-3 py-2 text-sm sm:col-span-2" role="status"
              [class]="difference() > 0 ? 'border-green-200 bg-green-50 text-green-900' : 'border-amber-200 bg-amber-50 text-amber-900'">
              @if (difference() > 0) { <strong class="tabular-nums">{{ difference() | number: '1.0-0' }}</strong> more is recorded as money received into the account below. }
              @else { <strong class="tabular-nums">{{ -difference() | number: '1.0-0' }}</strong> less is recorded as a correction taken out of the account below. }
              The balance and later years follow.
            </p>
          }
          <label>Date<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" type="date" formControlName="date" [min]="currentYear() + '-01-01'" [max]="today()" [attr.aria-invalid]="submitted() && form.controls.date.invalid" />
          </label>
          <app-payment-mode-fields [form]="form.controls.payment" [amount]="difference()" direction="in" [showErrors]="submitted()" [active]="open()" />
          <label class="sm:col-span-2">Reason for the change<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" formControlName="reason" maxlength="150" autocomplete="off" placeholder="e.g. Paid at the office, entered late"
              [attr.aria-invalid]="submitted() && form.controls.reason.invalid" />
          </label>
          @if (submitted() && problem()) { <p class="field-error sm:col-span-2" role="alert">{{ problem() }}</p> }
          @if (error()) { <p role="alert" class="error-notice sm:col-span-2">{{ error() }}</p> }
        </form>
      }
      <div dialog-actions>
        <button type="submit" form="month-edit-form" class="primary" [disabled]="busy() || !target()">{{ busy() ? 'Saving…' : 'Save change' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class MonthEditDialogComponent {
  private readonly billing = inject(BillingService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly target = input<MonthEditTarget | null>(null);
  readonly saved = output<RegularMonthEdit>();
  /** The month changed since it was opened: the caller reloads. */
  readonly stale = output<void>();
  readonly closed = output<void>();
  readonly today = signal(businessDate());
  readonly currentYear = computed(() => Number(this.today().slice(0, 4)));
  readonly busy = signal(false);
  readonly error = signal('');
  readonly submitted = signal(false);
  readonly form = new FormGroup({
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(0)]),
    date: new FormControl(businessDate(), { nonNullable: true, validators: [Validators.required] }),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    payment: paymentFields()
  });
  private readonly amount = toSignal(this.form.controls.amount.valueChanges, { initialValue: null });
  readonly current = computed(() => { const t = this.target(); return t ? t.row.months[t.month - 1] : 0; });
  readonly monthName = computed(() => MONTH_NAMES[(this.target()?.month ?? 1) - 1]);
  readonly difference = computed(() => { const a = this.amount(); return a === null || a === undefined || isNaN(+a) ? 0 : +a - this.current(); });

  constructor() {
    effect(() => { if (this.open()) untracked(() => this.reset()); });
  }

  private reset(): void {
    this.today.set(businessDate());
    this.form.reset({ amount: this.current(), date: this.today(), reason: '', payment: { paymentMode: 'Cash', accountId: null, reference: '' } });
    this.submitted.set(false); this.error.set('');
  }

  problem(): string {
    const c = this.form.controls;
    if (this.target()?.year !== this.currentYear() || Number(c.date.value.slice(0, 4)) !== this.currentYear()) return `Monthly payments can be changed only for the current year (${this.currentYear()}).`;
    if (c.amount.invalid) return 'Enter the new amount (0 or more).';
    if (!Number.isInteger(c.amount.value)) return 'Enter the amount in whole shillings.';
    if (this.difference() === 0) return `${this.monthName()} is already ${this.current()}. Enter a different amount.`;
    if (c.date.invalid) return 'Enter the date.';
    if (c.payment.controls.accountId.invalid) return 'Choose the bank account.';
    if (c.payment.controls.reference.invalid) return c.payment.controls.paymentMode.value === 'M-Pesa' ? 'Enter the M-Pesa code.' : 'Enter the bank reference.';
    if (!c.reason.value.trim()) return 'Give a reason for the change.';
    return '';
  }

  async save(): Promise<void> {
    const t = this.target(); if (this.busy() || !t) return;
    this.submitted.set(true); this.error.set('');
    if (this.problem()) { this.form.markAllAsTouched(); return; }
    const v = this.form.getRawValue();
    this.busy.set(true);
    try {
      const edit = await this.billing.editMonth(t.row.rowId, t.month, {
        expected: this.current(), amount: v.amount!, date: v.date, mode: v.payment.paymentMode,
        accountId: v.payment.paymentMode === 'Bank transfer' ? v.payment.accountId : null,
        reference: v.payment.reference.trim().toUpperCase() || null, reason: v.reason.trim()
      });
      this.form.markAsPristine();
      this.saved.emit(edit);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.detail || failure?.message || 'The change could not be saved. Please try again.');
      if (failure?.status === 409) this.stale.emit();
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard change?', 'The month has not been changed.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
