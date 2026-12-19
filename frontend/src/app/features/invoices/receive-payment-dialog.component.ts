import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { isoDate } from '../accounts/accounts.service';
import { paymentFields } from '../money/money.service';
import { PaymentModeFieldsComponent } from '../money/payment-mode-fields.component';
import { CreditCustomerPickerComponent } from './credit-customer-picker.component';
import { CreditCustomer, Invoice, InvoicesService, Receipt } from './invoices.service';

/** A customer to preset (from Receivables): only the id, name and account are needed. */
export interface PaymentCustomer { id: number; name: string; account: string }
interface ApplyRow { invoice: Invoice; apply: number | null }

/**
 * M12 receive payment from a credit customer: Cash, M-Pesa or Bank transfer into its money account, applied to the customer's
 * unpaid invoices oldest first (each amount editable). Save is blocked until the whole amount is applied (Unapplied 0).
 */
@Component({
  selector: 'app-receive-payment-dialog', imports: [ReactiveFormsModule, DialogComponent, PaymentModeFieldsComponent, CreditCustomerPickerComponent, DecimalPipe, DatePipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" (dismissed)="cancel()" title="Receive payment"
      [description]="customer() ? customer()!.name + ' · ' + customer()!.account : 'Payments are applied to unpaid invoices, oldest first.'">
      <form id="receive-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        <div class="sm:col-span-2">
          <span class="block text-sm font-medium">Customer<span class="text-red-600" aria-hidden="true"> *</span></span>
          @if (presetLocked() && customer(); as c) {
            <div class="mt-1 flex items-center gap-2 rounded-md border border-blue-300 bg-blue-50 px-3 py-2 text-sm">
              <span class="min-w-0 flex-1 truncate"><strong>{{ c.name }}</strong> · {{ c.account }} · owes <strong class="tabular-nums">{{ owed() | number: '1.2-2' }}</strong> on invoices</span>
            </div>
          } @else {
            <app-credit-customer-picker class="mt-1" [value]="picked()" [owingOnly]="true" placeholder="Search customers who owe on invoices…"
              emptyText="No credit customer with unpaid invoices matches." [invalid]="submitted() && !customer()" [autofocus]="true" [disabled]="busy()"
              (picked)="chooseCustomer($event)" />
          }
        </div>
        <label>Amount received<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="number" inputmode="decimal" step="0.01" min="0.01" [max]="owed() || null" formControlName="amount"
            [attr.aria-invalid]="invalid('amount')" />
        </label>
        <label>Date received<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="date" formControlName="date" [max]="today" [attr.aria-invalid]="invalid('date')" />
        </label>
        <app-payment-mode-fields [form]="form.controls.payment" [amount]="amount()" direction="in" [showErrors]="submitted()" [active]="open()" />
        <label class="sm:col-span-2">Notes<span class="font-normal text-slate-500"> (optional)</span>
          <input class="mt-1" formControlName="notes" maxlength="255" autocomplete="off" />
        </label>

        @if (customer()) {
          <section class="overflow-hidden rounded-md border border-slate-300 sm:col-span-2" aria-label="Apply to invoices">
            <div class="max-h-56 overflow-auto">
              @if (invoicesLoading()) { <p class="p-4 text-center text-sm text-slate-500" role="status">Loading invoices…</p> }
              @else if (rows().length === 0) { <p class="p-4 text-center text-sm text-slate-500">This customer has no unpaid invoices.</p> }
              @else {
                <table class="w-full min-w-[560px] border-collapse text-sm">
                  <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
                    <tr><th scope="col" class="px-3 py-2">Invoice</th><th scope="col" class="px-3 py-2">Date</th><th scope="col" class="px-3 py-2">Due</th>
                      <th scope="col" class="w-28 px-3 py-2 text-right">Balance</th><th scope="col" class="w-36 px-3 py-2 text-right">Apply</th></tr>
                  </thead>
                  <tbody>
                    @for (r of rows(); track r.invoice.id; let n = $index) {
                      <tr class="border-t border-slate-100">
                        <td class="whitespace-nowrap px-3 py-1.5 font-semibold">{{ r.invoice.number }}</td>
                        <td class="whitespace-nowrap px-3 py-1.5">{{ r.invoice.date | date: 'dd MMM yyyy' }}</td>
                        <td class="whitespace-nowrap px-3 py-1.5" [class.text-red-700]="r.invoice.status === 'Overdue'">{{ r.invoice.dueDate | date: 'dd MMM yyyy' }}</td>
                        <td class="px-3 py-1.5 text-right tabular-nums">{{ r.invoice.balance | number: '1.2-2' }}</td>
                        <td class="px-3 py-1"><input type="number" inputmode="decimal" step="0.01" min="0" [max]="r.invoice.balance"
                          [value]="r.apply ?? ''" (input)="setApply(n, $any($event.target).value)" [disabled]="busy()"
                          [attr.aria-label]="'Apply to ' + r.invoice.number" [attr.aria-invalid]="applyInvalid(r)" /></td>
                      </tr>
                    }
                  </tbody>
                </table>
              }
            </div>
            <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-t border-slate-200 bg-slate-50 px-3 py-2 text-sm">
              <span>Applied: <strong class="tabular-nums">{{ applied() | number: '1.2-2' }}</strong></span>
              <span>Unapplied: <strong class="tabular-nums" [class.text-red-700]="unapplied() !== 0" [class.text-green-800]="unapplied() === 0">{{ unapplied() | number: '1.2-2' }}</strong></span>
              <button type="button" class="ml-auto text-xs font-semibold text-blue-700 underline" [disabled]="busy()" (click)="applyOldestFirst()">Apply oldest first</button>
            </div>
          </section>
        }
        @if (submitted() && problem()) { <p class="field-error sm:col-span-2" role="alert">{{ problem() }}</p> }
        @if (error()) { <p role="alert" class="error-notice sm:col-span-2">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        <button type="submit" form="receive-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save payment' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class ReceivePaymentDialogComponent {
  private readonly invoices = inject(InvoicesService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  /** Preset from Receivables; the customer cannot then be changed. */
  readonly preset = input<PaymentCustomer | null>(null);
  readonly saved = output<Receipt>();
  readonly closed = output<void>();
  readonly today = isoDate();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly submitted = signal(false);
  readonly customer = signal<PaymentCustomer | null>(null);
  readonly presetLocked = signal(false);
  /** The customer chosen in the picker (not set for a preset). */
  readonly picked = signal<CreditCustomer | null>(null);
  readonly rows = signal<ApplyRow[]>([]);
  readonly invoicesLoading = signal(false);
  readonly amount = signal<number | null>(null);
  readonly owed = computed(() => round(this.rows().reduce((s, r) => s + r.invoice.balance, 0)));
  readonly applied = computed(() => round(this.rows().reduce((s, r) => s + (r.apply ?? 0), 0)));
  readonly unapplied = computed(() => round((Number(this.amount() ?? 0) || 0) - this.applied()));
  private invoiceTicket = 0;
  readonly form = new FormGroup({
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(0.01)]),
    date: new FormControl(isoDate(), { nonNullable: true, validators: [Validators.required] }),
    notes: new FormControl('', { nonNullable: true }),
    payment: paymentFields()
  });

  constructor() {
    effect(() => { if (this.open()) { const p = this.preset(); untracked(() => this.load(p)); } });
    // A new amount is applied oldest first again; the per-invoice amounts can then be edited.
    this.form.controls.amount.valueChanges.subscribe(v => { this.amount.set(v); this.applyOldestFirst(); });
  }


  invalid(name: 'amount' | 'date'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }
  applyInvalid(r: ApplyRow): boolean { return r.apply !== null && (r.apply < 0 || r.apply > r.invoice.balance || Math.round(r.apply * 100) / 100 !== r.apply); }

  problem(): string {
    if (!this.customer()) return 'Choose the customer who paid.';
    const c = this.form.controls;
    if (c.amount.invalid) return 'Enter the amount received.';
    if (c.date.invalid) return 'Enter the date received.';
    if (c.payment.controls.accountId.invalid) return 'Choose the bank account the money went into.';
    if (c.payment.controls.reference.invalid) return c.payment.controls.paymentMode.value === 'M-Pesa' ? 'Enter the M-Pesa code.' : 'Enter the bank reference.';
    const amount = c.amount.value!;
    if (Math.round(amount * 100) / 100 !== amount) return 'Amount: at most two decimal places.';
    if (amount > this.owed()) return `The customer owes ${this.owed().toFixed(2)} on invoices; the payment cannot be more.`;
    if (this.rows().some(r => this.applyInvalid(r))) return 'Each applied amount must be between zero and that invoice\'s balance.';
    if (this.unapplied() !== 0) return 'Apply the whole amount to invoices (Unapplied must be 0).';
    return '';
  }

  private load(preset: PaymentCustomer | null): void {
    this.form.reset({ amount: null, date: isoDate(), notes: '', payment: { paymentMode: 'Cash', accountId: null, reference: '' } });
    this.amount.set(null); this.rows.set([]);
    this.submitted.set(false); this.error.set('');
    this.customer.set(preset); this.presetLocked.set(preset !== null); this.picked.set(null);
    this.invoiceTicket++;
    if (preset) void this.loadInvoices(preset.id);
  }

  chooseCustomer(c: CreditCustomer | null): void {
    this.picked.set(c); this.rows.set([]); this.invoiceTicket++; this.form.markAsDirty();
    this.customer.set(c ? { id: c.id, name: c.name, account: c.account } : null);
    if (c) void this.loadInvoices(c.id); else this.form.controls.amount.setValue(null);
  }

  /** All the customer's unpaid invoices, oldest first; the amount defaults to the total owed and is applied oldest first. */
  private async loadInvoices(customerId: number): Promise<void> {
    const ticket = ++this.invoiceTicket;
    this.invoicesLoading.set(true); this.error.set('');
    try {
      const all: Invoice[] = [];
      for (let skip = 0; ; skip += 100) {
        const page = await this.invoices.invoices({ search: '', status: 'unpaid', from: '', to: '' }, skip, 100, customerId);
        all.push(...page.items);
        if (page.items.length === 0 || all.length >= page.total) break;
      }
      if (ticket !== this.invoiceTicket) return;
      all.sort((a, b) => a.date.localeCompare(b.date) || a.id - b.id);
      this.rows.set(all.map(invoice => ({ invoice, apply: null })));
      this.form.controls.amount.setValue(this.owed() || null);
    } catch (error) {
      if (ticket === this.invoiceTicket) this.error.set(error instanceof ApiError ? error.message : 'The customer\'s invoices could not be loaded.');
    } finally { if (ticket === this.invoiceTicket) this.invoicesLoading.set(false); }
  }

  applyOldestFirst(): void {
    let left = Math.max(0, Number(this.form.controls.amount.value ?? 0) || 0);
    this.rows.set(this.rows().map(r => {
      const apply = round(Math.min(left, r.invoice.balance)); left = round(left - apply);
      return { invoice: r.invoice, apply: apply > 0 ? apply : null };
    }));
  }
  setApply(n: number, value: string): void {
    const apply = value === '' ? null : Number(value);
    this.rows.set(this.rows().map((r, i) => i === n ? { invoice: r.invoice, apply: Number.isFinite(apply) ? apply : null } : r));
    this.form.markAsDirty();
  }

  async save(): Promise<void> {
    if (this.busy()) return;
    this.submitted.set(true); this.error.set('');
    const customer = this.customer();
    if (this.form.invalid || !customer || this.problem()) { this.form.markAllAsTouched(); return; }
    const v = this.form.getRawValue();
    this.busy.set(true);
    try {
      const receipt = await this.invoices.receive({
        customerId: customer.id, date: v.date, amount: v.amount!, mode: v.payment.paymentMode,
        accountId: v.payment.paymentMode === 'Bank transfer' ? v.payment.accountId : null,
        reference: v.payment.reference.trim().toUpperCase() || null, notes: v.notes.trim() || null,
        allocations: this.rows().filter(r => (r.apply ?? 0) > 0).map(r => ({ invoiceId: r.invoice.id, amount: r.apply! }))
      });
      this.form.markAsPristine();
      this.saved.emit(receipt);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 409 ? 'These invoices changed since you opened them (another payment was saved). Close and try again.'
        : failure?.detail || failure?.message || 'The payment could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard payment?', 'The payment has not been saved.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}

function round(value: number): number { return Math.round(value * 100) / 100; }
