import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { paymentFields } from '../money/money.service';
import { PaymentModeFieldsComponent } from '../money/payment-mode-fields.component';
import { AccountsService, dateOnly, Expense, ExpenseInput, isoDate, NamedItem, Supplier } from './accounts.service';

/**
 * M11 expense form (desktop AddExpense: type, amount, date, memo) plus the owner-approved choice: paid now (how it was paid) or
 * a bill to pay later (supplier and due date). Bills with payments stay bills and cannot drop below what was paid.
 */
@Component({
  selector: 'app-expense-dialog', imports: [ReactiveFormsModule, DialogComponent, DecimalPipe, DatePipe, PaymentModeFieldsComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()"
      [title]="!editable() ? 'Expense' : expenseId() === null ? 'New expense' : 'Edit expense'"
      [description]="expenseId() === null ? 'Record money spent, or a bill you will pay later.' : 'Expense ' + expenseId() + ' · entered by ' + (current()?.username || '-')">
      <form id="expense-form" [formGroup]="form" (ngSubmit)="save(false)" class="grid gap-3 sm:grid-cols-2" novalidate>
        <fieldset class="sm:col-span-2" [disabled]="!editable() || busy()">
          <legend class="text-sm font-semibold text-slate-700">Payment</legend>
          <div class="mt-1 grid grid-cols-2 gap-2" role="radiogroup">
            <label class="flex cursor-pointer items-center gap-2 rounded-md border px-3 py-2 text-sm font-normal"
              [class]="!payLater() ? 'border-blue-600 bg-blue-50 text-blue-900' : 'border-slate-300'">
              <input type="radio" class="!w-auto" formControlName="payLater" [value]="false" [attr.disabled]="hasPayments() ? true : null" />
              <span><strong class="block">Paid now</strong><span class="text-xs text-slate-500">Cash, M-Pesa, bank or cheque</span></span>
            </label>
            <label class="flex cursor-pointer items-center gap-2 rounded-md border px-3 py-2 text-sm font-normal"
              [class]="payLater() ? 'border-blue-600 bg-blue-50 text-blue-900' : 'border-slate-300'">
              <input type="radio" class="!w-auto" formControlName="payLater" [value]="true" />
              <span><strong class="block">Pay later (bill)</strong><span class="text-xs text-slate-500">Owed to a supplier</span></span>
            </label>
          </div>
        </fieldset>
        <label>Expense type<span class="text-red-600" aria-hidden="true"> *</span>
          <select class="mt-1" formControlName="typeId" required [attr.aria-invalid]="invalid('typeId')" data-dialog-initial-focus>
            <option [ngValue]="null" disabled>Choose a type</option>
            @for (t of types(); track t.id) { <option [ngValue]="t.id">{{ t.name }}</option> }
          </select>
        </label>
        <label>Amount<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="number" inputmode="decimal" step="0.01" min="0.01" formControlName="amount" [attr.aria-invalid]="invalid('amount')" />
        </label>
        <label>Date<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="date" formControlName="date" [max]="today" [attr.aria-invalid]="invalid('date')" />
        </label>
        <label>Supplier@if (payLater()) {<span class="text-red-600" aria-hidden="true"> *</span>} @else {<span class="font-normal text-slate-500"> (optional)</span>}
          <select class="mt-1" formControlName="supplierId" [attr.aria-invalid]="invalid('supplierId')">
            <option [ngValue]="null">{{ payLater() ? 'Choose a supplier' : 'None' }}</option>
            @for (s of supplierChoices(); track s.id) { <option [ngValue]="s.id">{{ s.name }}{{ s.active ? '' : ' (inactive)' }}</option> }
          </select>
        </label>
        @if (payLater()) {
          <label>Due date<span class="font-normal text-slate-500"> (optional)</span>
            <input class="mt-1" type="date" formControlName="dueDate" [min]="form.controls.date.value" [attr.aria-invalid]="invalid('dueDate')" />
          </label>
        } @else if (editable()) {
          <app-payment-mode-fields [form]="form.controls.payment" [amount]="amount()" direction="out" [showErrors]="submitted()" [active]="open()" />
        } @else if (current(); as e) {
          <p class="text-sm sm:col-span-2"><span class="text-slate-500">Paid by</span> {{ e.paymentMode || '-' }}@if (e.accountName) { · {{ e.accountName }}}@if (e.reference) { · {{ e.reference }}}</p>
        }
        <label class="sm:col-span-2">Memo<span class="font-normal text-slate-500"> (optional)</span>
          <input class="mt-1" formControlName="memo" maxlength="255" autocomplete="off" placeholder="What it was for" />
        </label>
        @if (isPaid() && canWrite()) { <p class="rounded-md border border-green-200 bg-green-50 px-3 py-2 text-sm text-green-900 sm:col-span-2" role="note">This expense is paid, so it can no longer be edited.</p> }
        @if (hasPayments()) {
          <section class="rounded-md border border-slate-200 bg-slate-50 p-3 text-sm sm:col-span-2" aria-label="Payments made">
            <p class="text-xs font-semibold text-slate-600">Payments made: {{ current()!.paid | number: '1.2-2' }} · balance {{ current()!.balance | number: '1.2-2' }}</p>
            <ul class="mt-1 grid gap-0.5">
              @for (p of current()!.payments; track p.id) {
                <li class="tabular-nums text-slate-700">{{ p.date | date: 'dd MMM yyyy' }} · {{ p.amount | number: '1.2-2' }} · {{ p.paymentMode }}@if (p.accountName) { · {{ p.accountName }}}@if (p.reference) { · {{ p.reference }}} · {{ p.username }}</li>
              }
            </ul>
          </section>
        }
        @if (submitted() && form.invalid) { <p class="field-error sm:col-span-2" role="alert">{{ problem() }}</p> }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        @if (editable()) {
          @if (expenseId() === null) { <button type="button" class="secondary mr-auto" [disabled]="busy()" (click)="save(true)">Save and add another</button> }
          <button type="submit" form="expense-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        } @else {
          <button type="button" class="primary" (click)="closed.emit()">Close</button>
        }
      </div>
    </app-dialog>`
})
export class ExpenseDialogComponent {
  private readonly accounts = inject(AccountsService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly expense = input<Expense | null>(null);
  readonly types = input<NamedItem[]>([]);
  readonly suppliers = input<Supplier[]>([]);
  readonly canWrite = input(false);
  readonly saved = output<Expense>();
  readonly closed = output<void>();
  readonly today = isoDate();
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly expenseId = signal<number | null>(null);
  readonly current = signal<Expense | null>(null);
  readonly payLater = signal(false);
  readonly amount = signal<number | null>(null);
  /** Paid expenses (paid now, fully paid bills, desktop entries) are view-only (owner, 19 Dec 2026); the server refuses edits too. */
  readonly isPaid = computed(() => this.current()?.status === 'Paid');
  readonly editable = computed(() => this.canWrite() && !this.isPaid());
  readonly hasPayments = computed(() => (this.current()?.payments.length ?? 0) > 0);
  /** Active suppliers, plus the one already on this expense even if it was made inactive since. */
  readonly supplierChoices = computed(() => this.suppliers().filter(s => s.active || s.id === this.current()?.supplierId));

  readonly form = new FormGroup({
    payLater: new FormControl(false, { nonNullable: true }),
    typeId: new FormControl<number | null>(null, [Validators.required]),
    amount: new FormControl<number | null>(null, [Validators.required, Validators.min(0.01)]),
    date: new FormControl(isoDate(), { nonNullable: true, validators: [Validators.required] }),
    supplierId: new FormControl<number | null>(null),
    dueDate: new FormControl('', { nonNullable: true }),
    payment: paymentFields(),
    memo: new FormControl('', { nonNullable: true })
  });

  constructor() {
    effect(() => { if (this.open()) { const e = this.expense(); untracked(() => this.load(e)); } });
    this.form.controls.payLater.valueChanges.subscribe(v => { this.payLater.set(v); this.rules(); });
    this.form.controls.amount.valueChanges.subscribe(v => this.amount.set(v));
  }

  private rules(): void {
    const later = this.form.controls.payLater.value;
    this.form.controls.supplierId.setValidators(later ? [Validators.required] : []);
    this.form.controls.supplierId.updateValueAndValidity({ emitEvent: false });
    // A bill paid later has no payment details now; the shared fields validate themselves while enabled.
    if (later || !this.editable()) this.form.controls.payment.disable({ emitEvent: false }); else this.form.controls.payment.enable({ emitEvent: false });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted());
  }
  problem(): string {
    const c = this.form.controls;
    if (c.typeId.invalid) return 'Choose an expense type.';
    if (c.amount.invalid) return 'Enter an amount greater than zero.';
    if (c.date.invalid) return 'Enter the date.';
    if (c.supplierId.invalid) return 'Choose the supplier you owe.';
    if (c.payment.controls.accountId.invalid) return 'Choose the bank account it was paid from.';
    if (c.payment.controls.reference.invalid) return c.payment.controls.paymentMode.value === 'M-Pesa' ? 'Enter the M-Pesa code.' : 'Enter the bank reference.';
    return 'Correct the highlighted entries.';
  }

  private load(e: Expense | null): void {
    this.current.set(e); this.expenseId.set(e?.id ?? null);
    this.form.reset({
      payLater: e?.payLater ?? false, typeId: e?.typeId ?? null, amount: e?.amount ?? null, date: e ? dateOnly(e.date) : isoDate(),
      supplierId: e?.supplierId ?? null, dueDate: dateOnly(e?.dueDate ?? null), memo: e?.memo ?? '',
      payment: { paymentMode: 'Cash', accountId: null, reference: '' }
    });
    this.amount.set(this.form.controls.amount.value);
    this.payLater.set(this.form.controls.payLater.value);
    if (!this.editable()) this.form.disable({ emitEvent: false }); else this.form.enable({ emitEvent: false });
    this.rules();
    this.submitted.set(false); this.error.set(''); this.conflict.set(false);
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || !this.editable() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    if (this.form.invalid) { this.form.markAllAsTouched(); return; }
    const v = this.form.getRawValue();
    if (Math.round(v.amount! * 100) / 100 !== v.amount) { this.error.set('Amount: at most two decimal places.'); return; }
    const input: ExpenseInput = {
      typeId: v.typeId!, amount: v.amount!, date: v.date, memo: v.memo.trim() || null, supplierId: v.supplierId, payLater: v.payLater,
      dueDate: v.payLater && v.dueDate ? v.dueDate : null, paymentMode: v.payLater ? null : v.payment.paymentMode,
      reference: v.payLater ? null : v.payment.reference.trim().toUpperCase() || null,
      accountId: v.payLater || v.payment.paymentMode !== 'Bank transfer' ? null : v.payment.accountId
    };
    const id = this.expenseId(), current = this.current();
    this.busy.set(true);
    try {
      const result = id !== null && current ? await this.accounts.updateExpense(id, current.version, input) : await this.accounts.createExpense(input);
      this.saved.emit(result);
      if (addAnother) this.load(null); else this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && id !== null);
      this.error.set(failure?.detail || failure?.message || 'The expense could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    const id = this.expenseId(); if (id === null || this.busy()) return;
    this.busy.set(true);
    try { this.load(await this.accounts.expense(id)); this.error.set('The latest saved values are shown. Enter your changes again, then save.'); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The expense could not be loaded.'); }
    finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.editable() && this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved expense entries will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
