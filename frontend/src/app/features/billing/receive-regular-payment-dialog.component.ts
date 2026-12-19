import { DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, OnDestroy, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { isoDate } from '../accounts/accounts.service';
import { paymentFields } from '../money/money.service';
import { PaymentModeFieldsComponent } from '../money/payment-mode-fields.component';
import { BillingService, RegularCustomer, RegularPayment } from './billing.service';

/**
 * M13 receive a payment from a regular customer: Cash, M-Pesa or Bank transfer, in whole shillings. The server files it under the
 * month received (as the desktop does), records it as income in the money account and keeps every value it changed.
 */
@Component({
  selector: 'app-receive-regular-payment-dialog', imports: [ReactiveFormsModule, DialogComponent, PaymentModeFieldsComponent, DecimalPipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" (dismissed)="cancel()" title="Receive payment"
      [description]="customer() ? customer()!.name + ' · ' + customer()!.account : 'Regular customer payment, filed under the month it was received.'">
      <form id="regular-receive-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        <div class="sm:col-span-2">
          <span class="block text-sm font-medium">Customer<span class="text-red-600" aria-hidden="true"> *</span></span>
          @if (customer(); as c) {
            <div class="mt-1 flex items-center gap-2 rounded-md border border-blue-300 bg-blue-50 px-3 py-2 text-sm">
              <span class="min-w-0 flex-1 truncate"><strong>{{ c.name }}</strong> · {{ c.account }} · {{ c.estateName || '-' }} {{ c.houseNo }}
                @if (c.status !== 'Active') { · <span class="text-amber-800">{{ c.status }}</span> }
                · balance {{ c.year }}: <strong class="tabular-nums">{{ c.balance | number: '1.2-2' }}</strong></span>
              <button type="button" class="text-xs font-semibold text-blue-700 underline" [disabled]="busy()" (click)="customer.set(null)">Change</button>
            </div>
          } @else {
            <input class="mt-1" type="search" placeholder="Search by name, account, phone or house" maxlength="100" autocomplete="off"
              [attr.aria-invalid]="submitted() && !customer()" (input)="onSearch($any($event.target).value)" data-dialog-initial-focus />
            <ul class="mt-1 max-h-48 overflow-auto rounded-md border border-slate-200" aria-label="Matching customers">
              @if (searching()) { <li class="p-3 text-sm text-slate-500" role="status">Searching…</li> }
              @else if (results().length === 0) { <li class="p-3 text-sm text-slate-500">No customer with a billing year matches.</li> }
              @for (r of results(); track r.account) {
                <li><button type="button" class="flex w-full gap-2 border-t border-slate-100 px-3 py-1.5 text-left text-sm hover:bg-blue-50" (click)="choose(r)">
                  <span class="min-w-0 flex-1 truncate"><strong>{{ r.name }}</strong> · {{ r.account }} · {{ r.estateName || '-' }} {{ r.houseNo }}</span>
                  <span class="tabular-nums text-slate-600">{{ r.balance | number: '1.2-2' }}</span></button></li>
              }
            </ul>
          }
        </div>
        <label>Amount received (whole shillings)<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="number" inputmode="numeric" step="1" min="1" formControlName="amount" [attr.aria-invalid]="invalid('amount')" />
        </label>
        <label>Date received<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="date" formControlName="date" [max]="today" [attr.aria-invalid]="invalid('date')" />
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
export class ReceiveRegularPaymentDialogComponent implements OnDestroy {
  private readonly billing = inject(BillingService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly saved = output<RegularPayment>();
  readonly closed = output<void>();
  readonly today = isoDate();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly submitted = signal(false);
  readonly customer = signal<RegularCustomer | null>(null);
  readonly results = signal<RegularCustomer[]>([]);
  readonly searching = signal(false);
  private ticket = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;
  readonly form = new FormGroup({
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(1)]),
    date: new FormControl(isoDate(), { nonNullable: true, validators: [Validators.required] }),
    notes: new FormControl('', { nonNullable: true }),
    payment: paymentFields()
  });

  constructor() {
    effect(() => { if (this.open()) untracked(() => this.reset()); });
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }

  private reset(): void {
    this.form.reset({ amount: null, date: isoDate(), notes: '', payment: { paymentMode: 'M-Pesa', accountId: null, reference: '' } });
    this.customer.set(null); this.results.set([]); this.submitted.set(false); this.error.set('');
    void this.search('');
  }

  onSearch(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => void this.search(value), 300); }
  private async search(value: string): Promise<void> {
    const ticket = ++this.ticket;
    this.searching.set(true);
    try { const found = await this.billing.customers(value); if (ticket === this.ticket) this.results.set(found); }
    catch { if (ticket === this.ticket) this.results.set([]); }
    finally { if (ticket === this.ticket) this.searching.set(false); }
  }
  choose(c: RegularCustomer): void { this.customer.set(c); this.form.markAsDirty(); }

  invalid(name: 'amount' | 'date'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }
  problem(): string {
    if (!this.customer()) return 'Choose the customer who paid.';
    const c = this.form.controls;
    if (c.amount.invalid) return 'Enter the amount received.';
    if (!Number.isInteger(c.amount.value)) return 'Enter the amount in whole shillings.';
    if (c.date.invalid) return 'Enter the date received.';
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
        reference: v.payment.reference.trim().toUpperCase() || null, notes: v.notes.trim() || null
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
