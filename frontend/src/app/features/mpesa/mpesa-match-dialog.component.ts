import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, MpesaPayment } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { businessDate } from '../../core/business-time';
import { BillingService, MONTH_NAMES, RegularCustomer, RegularOpenMonths, RegularPayment } from '../billing/billing.service';
import { RegularCustomerPickerComponent } from '../billing/regular-customer-picker.component';
import { MpesaMatchCandidate, MpesaService } from './mpesa.service';

@Component({
  selector: 'app-mpesa-match-dialog',
  imports: [DialogComponent, ReactiveFormsModule, DatePipe, DecimalPipe, RegularCustomerPickerComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" title="Match M-Pesa receipt"
      description="Confirm the customer and month. The full receipt is posted once as billing income into Mobile money." (dismissed)="cancel()">
      @if (payment(); as p) {
        <div class="mb-3 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm">
          <p class="font-semibold">{{ p.transactionNumber }} · {{ p.amount | number: '1.2-2' }}</p>
          <p class="text-slate-600">M-Pesa payer: {{ p.customerName || '-' }} · {{ p.tel || '-' }}</p>
          <p class="text-xs text-slate-500">Original receipt entry date: {{ p.entryDate ? (p.entryDate | date: 'dd MMM yyyy') : '-' }}. Credited to {{ form.controls.year.value ?? currentYear() }}.</p>
        </div>
        <form id="mpesa-match-form" [formGroup]="form" (ngSubmit)="save()" novalidate>
          <fieldset class="grid gap-3 sm:grid-cols-2" [disabled]="busy()">
            <div class="sm:col-span-2">
              <p class="text-sm font-medium">Suggested customers</p>
              @if (loadingCandidates()) { <p class="text-sm text-slate-500" role="status">Checking saved M-Pesa names and phone numbers…</p> }
              @else if (candidateError()) { <p class="field-error" role="alert">{{ candidateError() }}</p> }
              @else if (!candidates().length) { <p class="text-xs text-slate-500">No exact saved name or phone match. Search for the customer below.</p> }
              @else {
                <p class="mb-1 text-xs text-slate-500">{{ candidates().length }} possible match(es). Select and check the account; no customer is chosen automatically.</p>
                <div class="grid max-h-36 gap-1 overflow-auto rounded-md border border-slate-200 p-1">
                  @for (c of candidates(); track c.account) {
                    <button type="button" class="rounded px-2 py-1 text-left text-sm hover:bg-blue-50 disabled:opacity-50" (click)="choose(c)">
                      <strong>{{ c.name }}</strong> · {{ c.account }} · {{ c.estateName || '-' }} {{ c.houseNo }}
                      <span class="block text-xs text-slate-500">{{ c.contact || '-' }} · {{ c.matchReason }}</span>
                    </button>
                  }
                </div>
              }
            </div>
            <div class="sm:col-span-2">
              <span class="block text-sm font-medium">Customer *</span>
              <app-regular-customer-picker class="mt-1" [value]="customer()" [disabled]="busy()" [autofocus]="true" [invalid]="submitted() && !customer()" (picked)="choose($event)" />
              @if (customer(); as c) { <p class="mt-1 text-xs text-slate-600">Selected: {{ c.name }} · {{ c.account }} · {{ c.estateName || '-' }} {{ c.houseNo }} · {{ c.status }}</p> }
            </div>
            @if (loadingMonths()) { <p class="text-sm text-slate-500 sm:col-span-2" role="status">Loading open months…</p> }
            @else if (customer() && !years().length) { <p class="text-sm text-amber-800 sm:col-span-2">No open billed month to match to. Generate this year's billing if missing, or review existing payments. Matching goes to the latest billing year (from {{ currentYear() }}).</p> }
            <div><span class="text-sm">Billing year</span><p class="mt-1 font-semibold">{{ form.controls.year.value }} <span class="text-xs font-normal text-slate-500">{{ form.controls.year.value === currentYear() ? 'Current year' : 'Latest list generated' }}</span></p></div>
            <label>Month paid for *<select class="mt-1" formControlName="month"><option [ngValue]="null">Choose month</option>
              @for (m of months(); track m) { <option [ngValue]="m">{{ monthNames[m - 1] }}</option> }
            </select></label>
            <label>Posting date *<input class="mt-1" type="date" formControlName="date" [min]="currentYear() + '-01-01'" [max]="today()" /></label>
            <p class="self-center text-xs text-slate-500">The whole amount goes to this month; it is never split. Suggestions and Cancel do not write anything.</p>
          </fieldset>
          @if (error()) { <p class="error-notice mt-3" role="alert">{{ error() }}</p> }
        </form>
      }
      <div dialog-actions>
        <button type="submit" form="mpesa-match-form" class="primary" [disabled]="busy() || loadingMonths() || !payment()">{{ busy() ? 'Matching…' : 'Match and post payment' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class MpesaMatchDialogComponent {
  private readonly mpesa = inject(MpesaService);
  private readonly billing = inject(BillingService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly payment = input<MpesaPayment | null>(null);
  readonly saved = output<RegularPayment>();
  readonly closed = output<void>();
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly candidateError = signal('');
  readonly loadingCandidates = signal(false);
  readonly candidates = signal<MpesaMatchCandidate[]>([]);
  readonly customer = signal<RegularCustomer | null>(null);
  readonly years = signal<RegularOpenMonths[]>([]);
  readonly months = signal<number[]>([]);
  readonly loadingMonths = signal(false);
  readonly monthNames = MONTH_NAMES;
  readonly today = signal(businessDate());
  readonly currentYear = computed(() => Number(this.today().slice(0, 4)));
  private candidateTicket = 0;
  private monthsTicket = 0;
  readonly form = new FormGroup({
    year: new FormControl<number | null>(null, Validators.required),
    month: new FormControl<number | null>(null, Validators.required),
    date: new FormControl(businessDate(), { nonNullable: true, validators: [Validators.required] })
  });

  constructor() {
    effect(() => {
      const open = this.open(); const p = this.payment();
      untracked(() => {
        ++this.candidateTicket; ++this.monthsTicket;
        if (open && p) void this.reset(p);
      });
    });
    this.form.controls.year.valueChanges.subscribe(year => {
      this.months.set(this.years().find(y => y.year === year)?.open ?? []);
      this.form.controls.month.setValue(null);
    });
  }

  private async reset(p: MpesaPayment): Promise<void> {
    this.today.set(businessDate());
    this.form.reset({ year: null, month: null, date: this.today() });
    this.customer.set(null); this.years.set([]); this.months.set([]); this.loadingMonths.set(false);
    this.error.set(''); this.candidateError.set(''); this.submitted.set(false); this.candidates.set([]);
    const ticket = ++this.candidateTicket; this.loadingCandidates.set(true);
    try { const rows = await this.mpesa.candidates(p.id); if (ticket === this.candidateTicket) this.candidates.set(rows); }
    catch (error) { if (ticket === this.candidateTicket) this.candidateError.set(this.message(error, 'Suggestions could not be loaded. Search for the customer below.')); }
    finally { if (ticket === this.candidateTicket) this.loadingCandidates.set(false); }
  }

  async choose(customer: RegularCustomer | null): Promise<void> {
    if (this.busy()) return;
    const ticket = ++this.monthsTicket;
    this.customer.set(customer); this.form.markAsDirty(); this.years.set([]); this.form.controls.year.setValue(null); this.error.set('');
    this.loadingMonths.set(!!customer);
    if (!customer) return;
    try {
      const years = (await this.billing.openMonths(customer.account)).filter(y => y.year >= this.currentYear() && y.open.length > 0);
      if (ticket !== this.monthsTicket) return;
      this.years.set(years);
      this.form.controls.year.setValue(years[0]?.year ?? null);
    } catch (error) { if (ticket === this.monthsTicket) this.error.set(this.message(error, 'Open months could not be loaded. Choose the customer again to retry.')); }
    finally { if (ticket === this.monthsTicket) this.loadingMonths.set(false); }
  }

  async save(): Promise<void> {
    if (this.busy() || this.loadingMonths()) return;
    this.submitted.set(true); this.error.set('');
    const p = this.payment(); const customer = this.customer(); const v = this.form.getRawValue();
    if (!p || !customer || this.form.invalid) { this.error.set('Choose the customer, an open month and the date received.'); this.form.markAllAsTouched(); return; }
    if (p.amount === null || !Number.isInteger(p.amount) || p.amount <= 0) { this.error.set('This receipt must have a positive amount in whole shillings. Ask an administrator to check the source message.'); return; }
    if (v.date > this.today()) { this.error.set('Date received cannot be in the future.'); return; }
    if ((v.year ?? 0) < this.currentYear() || Number(v.date.slice(0, 4)) !== this.currentYear()) { this.error.set(`The posting date must be in the current year (${this.currentYear()}).`); return; }
    this.busy.set(true);
    try {
      if (!await this.dialogs.confirm('Post M-Pesa payment?', `${p.transactionNumber}: ${p.amount.toLocaleString()} to ${customer.name} (${customer.account}), ${MONTH_NAMES[v.month! - 1]} ${v.year}. This records income into Mobile money.`, 'Post payment', 'Keep editing')) return;
      const payment = await this.mpesa.match(p.id, { account: customer.account, year: v.year!, month: v.month!, date: v.date, expectedTransactionNumber: p.transactionNumber, expectedAmount: p.amount, expectedMatchRevision: p.matchRevision });
      this.form.markAsPristine(); this.saved.emit(payment); this.closed.emit();
    } catch (error) { this.error.set(this.message(error, 'Matching could not be confirmed. Refresh the M-Pesa and billing lists before trying again.')); }
    finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard matching?', 'No payment has been posted.', 'Discard', 'Keep editing')) return;
    ++this.candidateTicket; ++this.monthsTicket; this.closed.emit();
  }
  private message(error: unknown, fallback: string): string { return error instanceof ApiError ? error.detail || error.message : fallback; }
}
