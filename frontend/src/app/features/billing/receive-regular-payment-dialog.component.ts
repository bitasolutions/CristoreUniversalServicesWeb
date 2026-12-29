import { DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { businessDate } from '../../core/business-time';
import { paymentFields } from '../money/money.service';
import { PaymentModeFieldsComponent } from '../money/payment-mode-fields.component';
import { BillingService, MONTH_NAMES, RegularCustomer, RegularOpenMonths, RegularPayment } from './billing.service';
import { RegularCustomerPickerComponent } from './regular-customer-picker.component';

/**
 * M13 receive a payment from a regular customer: Cash, M-Pesa or Bank transfer, in whole shillings, FOR a month the user picks
 * (only billed months with nothing paid). The whole amount goes to that month, never split (owner, 21 December 2026): the balance
 * (months due x charges + B/F - paid) then shows what is covered. The server records it as income and keeps every value it changed.
 */
@Component({
  selector: 'app-receive-regular-payment-dialog', imports: [ReactiveFormsModule, DialogComponent, PaymentModeFieldsComponent, DecimalPipe, RegularCustomerPickerComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" (dismissed)="cancel()" title="Receive payment"
      [description]="customer() ? customer()!.name + ' · ' + customer()!.account : 'Regular customer payment, for a month with nothing paid yet.'">
      <form id="regular-receive-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        <div class="sm:col-span-2">
          <span class="block text-sm font-medium">Customer<span class="text-red-600" aria-hidden="true"> *</span></span>
          <app-regular-customer-picker class="mt-1" [value]="customer()" [invalid]="submitted() && !customer()" [disabled]="busy()" [autofocus]="true" (picked)="choose($event)" />
          @if (customer(); as c) {
            <p class="mt-1 text-xs text-slate-600">{{ c.account }} · {{ c.estateName || '-' }} {{ c.houseNo }}
              @if (c.status !== 'Active') { · <span class="text-amber-800">{{ c.status }}</span> }
              @if (c.year) { · balance {{ c.year }}: <strong class="tabular-nums">{{ c.balance | number: '1.2-2' }}</strong> }</p>
          }
        </div>
        @if (customer()) {
          @if (loadingMonths()) { <p class="text-sm text-slate-500 sm:col-span-2" role="status">Loading open months…</p> }
          @else if (openYears().length === 0) {
            <p class="rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900 sm:col-span-2" role="note">
              No open month to pay for. Generate this year's billing if missing, or review its existing payments. Payments go to the latest billing year (from {{ currentYear() }}).</p>
          } @else {
            <div><span class="text-sm">Billing year</span><p class="mt-1 font-semibold">{{ form.controls.year.value }} <span class="text-xs font-normal text-slate-500">{{ form.controls.year.value === currentYear() ? 'Current year' : 'Latest list generated' }}</span></p></div>
            <label>Month paid for<span class="text-red-600" aria-hidden="true"> *</span>
              <select class="mt-1" formControlName="month" [attr.aria-invalid]="submitted() && form.controls.month.invalid">
                <option [ngValue]="null">Choose the month</option>
                @for (m of openInYear(); track m) { <option [ngValue]="m">{{ monthNames[m - 1] }}</option> }
              </select>
              <span class="mt-1 block text-xs text-slate-500">Only months with nothing paid. The whole amount goes to this month.</span>
            </label>
          }
        }
        <label>Amount received (whole shillings)<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="number" inputmode="numeric" step="1" min="1" formControlName="amount" [attr.aria-invalid]="invalid('amount')" />
        </label>
        <label>Date received<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="date" formControlName="date" [min]="currentYear() + '-01-01'" [max]="today()" [attr.aria-invalid]="invalid('date')" />
        </label>
        <app-payment-mode-fields [form]="form.controls.payment" [amount]="form.controls.amount.value" direction="in" [showErrors]="submitted()" [active]="open()" />
        <label class="sm:col-span-2">Notes<span class="font-normal text-slate-500"> (optional)</span>
          <input class="mt-1" formControlName="notes" maxlength="255" autocomplete="off" />
        </label>
        @if (submitted() && problem()) { <p class="field-error sm:col-span-2" role="alert">{{ problem() }}</p> }
        @if (error()) { <p role="alert" class="error-notice sm:col-span-2">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        <button type="submit" form="regular-receive-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save payment' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class ReceiveRegularPaymentDialogComponent {
  private readonly billing = inject(BillingService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly saved = output<RegularPayment>();
  readonly closed = output<void>();
  readonly today = signal(businessDate());
  readonly currentYear = computed(() => Number(this.today().slice(0, 4)));
  readonly busy = signal(false);
  readonly error = signal('');
  readonly submitted = signal(false);
  readonly customer = signal<RegularCustomer | null>(null);
  readonly monthNames = MONTH_NAMES;
  readonly loadingMonths = signal(false);
  readonly openYears = signal<RegularOpenMonths[]>([]);
  readonly openInYear = signal<number[]>([]);
  private monthsTicket = 0;
  readonly form = new FormGroup({
    year: new FormControl<number | null>(null, Validators.required),
    month: new FormControl<number | null>(null, Validators.required),
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(1)]),
    date: new FormControl(businessDate(), { nonNullable: true, validators: [Validators.required] }),
    notes: new FormControl('', { nonNullable: true }),
    payment: paymentFields()
  });

  constructor() {
    effect(() => { if (this.open()) untracked(() => this.reset()); });
    this.form.controls.year.valueChanges.subscribe(y => {
      this.openInYear.set(this.openYears().find(o => o.year === y)?.open ?? []);
      if (!this.openInYear().includes(this.form.controls.month.value ?? 0)) this.form.controls.month.setValue(null);
    });
  }

  private reset(): void {
    this.today.set(businessDate());
    this.form.reset({ year: null, month: null, amount: null, date: this.today(), notes: '', payment: { paymentMode: 'M-Pesa', accountId: null, reference: '' } });
    this.customer.set(null); this.submitted.set(false); this.error.set(''); this.openYears.set([]); this.openInYear.set([]);
  }

  choose(c: RegularCustomer | null): void {
    this.customer.set(c); this.form.markAsDirty();
    this.openYears.set([]); this.form.controls.year.setValue(null);
    if (c) void this.loadMonths(c.account);
  }

  /** The server offers only the payable year: the current one, or next year once its list exists. Never an older year. */
  private async loadMonths(account: string): Promise<void> {
    const ticket = ++this.monthsTicket;
    this.loadingMonths.set(true);
    try {
      const years = (await this.billing.openMonths(account)).filter(y => y.year >= this.currentYear() && y.open.length > 0);
      if (ticket !== this.monthsTicket) return;
      this.openYears.set(years);
      const pick = years[0] ?? null;
      this.form.controls.year.setValue(pick?.year ?? null);
    } catch (error) {
      if (ticket === this.monthsTicket) this.error.set(error instanceof ApiError ? error.message : 'The open months could not be loaded.');
    } finally { if (ticket === this.monthsTicket) this.loadingMonths.set(false); }
  }

  invalid(name: 'amount' | 'date'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }
  problem(): string {
    if (!this.customer()) return 'Choose the customer who paid.';
    const c = this.form.controls;
    if (this.loadingMonths()) return 'Wait for the open months to load.';
    if (c.year.invalid || c.month.invalid) return this.openYears().length ? 'Choose the month being paid for.' : 'This customer has no open month to pay for.';
    if (c.amount.invalid) return 'Enter the amount received.';
    if (!Number.isInteger(c.amount.value)) return 'Enter the amount in whole shillings.';
    if (c.date.invalid) return 'Enter the date received.';
    if ((c.year.value ?? 0) < this.currentYear() || Number(c.date.value.slice(0, 4)) !== this.currentYear()) return `The payment date must be in the current year (${this.currentYear()}).`;
    if (c.payment.controls.accountId.invalid) return 'Choose the bank account the money went into.';
    if (c.payment.controls.reference.invalid) return c.payment.controls.paymentMode.value === 'M-Pesa' ? 'Enter the M-Pesa code.' : 'Enter the bank reference.';
    return '';
  }

  async save(): Promise<void> {
    if (this.busy()) return;
    this.submitted.set(true); this.error.set('');
    const customer = this.customer();
    if (this.form.invalid || !customer || this.problem()) { this.form.markAllAsTouched(); return; }
    const v = this.form.getRawValue();
    this.busy.set(true);
    try {
      const payment = await this.billing.receive({
        account: customer.account, date: v.date, amount: v.amount!, mode: v.payment.paymentMode,
        accountId: v.payment.paymentMode === 'Bank transfer' ? v.payment.accountId : null,
        reference: v.payment.reference.trim().toUpperCase() || null, notes: v.notes.trim() || null, year: v.year!, month: v.month!
      });
      this.form.markAsPristine();
      this.saved.emit(payment);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.detail || failure?.message || 'The payment could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard payment?', 'The payment has not been saved.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
