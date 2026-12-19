import { DecimalPipe } from '@angular/common';
import { Component, computed, DestroyRef, effect, inject, input, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ReactiveFormsModule, Validators } from '@angular/forms';
import { startWith } from 'rxjs';
import { kindForMode, MONEY_MODES, MoneyAccount, MoneyService, PaymentFields } from './money.service';

/**
 * M12 shared payment fields for money in (payments received) and money out (expense payments): mode, the account it uses
 * (fixed for Cash and M-Pesa, chosen for Bank transfer), reference (required for M-Pesa and Bank transfer) and the account
 * balance after this payment, in red when it goes below zero (allowed: an opening balance may be unknown).
 */
@Component({
  selector: 'app-payment-mode-fields', imports: [ReactiveFormsModule, DecimalPipe], host: { class: 'contents' },
  template: `
    <ng-container [formGroup]="form()">
      <label>How it was paid<span class="text-red-600" aria-hidden="true"> *</span>
        <select class="mt-1" formControlName="paymentMode">
          @for (m of modes; track m) { <option [value]="m">{{ m }}</option> }
        </select>
      </label>
      @if (mode() === 'Bank transfer') {
        <label>Bank account<span class="text-red-600" aria-hidden="true"> *</span>
          <select class="mt-1" formControlName="accountId" [attr.aria-invalid]="showErrors() && form().controls.accountId.invalid">
            <option [ngValue]="null">Choose a bank account</option>
            @for (a of banks(); track a.id) { <option [ngValue]="a.id">{{ a.name }}@if (a.accountNumber) { · {{ a.accountNumber }}}</option> }
          </select>
          @if (loaded() && banks().length === 0) { <span class="mt-1 block text-xs text-slate-500">No active bank account yet. Add one under Accounts › Money accounts.</span> }
        </label>
      } @else {
        <div><span class="block text-sm font-medium">Account</span>
          <p class="mt-1 rounded-md border border-slate-200 bg-slate-50 px-3 py-2 text-sm">{{ account()?.name ?? (loaded() ? 'Not found' : '…') }}</p>
        </div>
      }
      <label>Reference@if (mode() !== 'Cash') {<span class="text-red-600" aria-hidden="true"> *</span>} @else {<span class="font-normal text-slate-500"> (optional)</span>}
        <input class="mt-1 uppercase" formControlName="reference" maxlength="50" autocomplete="off"
          [placeholder]="mode() === 'M-Pesa' ? 'M-Pesa code' : mode() === 'Bank transfer' ? 'Bank reference' : 'Receipt number'"
          [attr.aria-invalid]="showErrors() && form().controls.reference.invalid" />
      </label>
      @if (account(); as a) {
        <p class="self-end pb-2 text-sm text-slate-600">{{ a.name }} balance after: <strong class="tabular-nums" [class.text-red-700]="after()! < 0">{{ after() | number: '1.2-2' }}</strong></p>
      }
      @if (error()) { <p class="field-error sm:col-span-2" role="alert">{{ error() }}</p> }
    </ng-container>`
})
export class PaymentModeFieldsComponent {
  private readonly money = inject(MoneyService);
  private readonly destroyRef = inject(DestroyRef);
  readonly form = input.required<PaymentFields>();
  readonly amount = input<number | null>(null);
  readonly direction = input<'in' | 'out'>('out');
  readonly showErrors = input(false);
  /** The host dialog's open state: balances are reloaded each time it opens, so "balance after" includes payments saved since. */
  readonly active = input(true);
  readonly modes = MONEY_MODES;
  readonly accounts = signal<MoneyAccount[]>([]);
  readonly loaded = signal(false);
  readonly error = signal('');
  private readonly formValue = signal<{ paymentMode: string; accountId: number | null }>({ paymentMode: 'Cash', accountId: null });
  readonly mode = computed(() => this.formValue().paymentMode);
  readonly banks = computed(() => this.accounts().filter(a => a.kind === 'Bank' && a.active));
  readonly account = computed(() => {
    const v = this.formValue();
    const kind = kindForMode(v.paymentMode);
    return kind === 'Bank' ? this.accounts().find(a => a.id === v.accountId) ?? null : this.accounts().find(a => a.kind === kind && a.active) ?? null;
  });
  readonly after = computed(() => {
    const a = this.account(); if (!a) return null;
    const amount = Number(this.amount() ?? 0) || 0;
    return a.balance + (this.direction() === 'in' ? amount : -amount);
  });

  constructor() {
    effect(() => { if (this.active()) untracked(() => void this.load()); });
    effect(() => {
      const form = this.form();
      untracked(() => {
        form.valueChanges.pipe(startWith(form.getRawValue()), takeUntilDestroyed(this.destroyRef)).subscribe(() => {
          const v = form.getRawValue();
          this.formValue.set({ paymentMode: v.paymentMode, accountId: v.accountId });
          this.applyValidators(form, v.paymentMode);
        });
      });
    });
  }

  private applyValidators(form: PaymentFields, mode: string): void {
    const bank = mode === 'Bank transfer';
    const account = form.controls.accountId, reference = form.controls.reference;
    const accountRequired = account.hasValidator(Validators.required), referenceRequired = reference.hasValidator(Validators.required);
    if (bank !== accountRequired) { if (bank) account.addValidators(Validators.required); else account.removeValidators(Validators.required); account.updateValueAndValidity({ emitEvent: false }); }
    if ((mode !== 'Cash') !== referenceRequired) {
      if (mode !== 'Cash') reference.addValidators(Validators.required); else reference.removeValidators(Validators.required);
      reference.updateValueAndValidity({ emitEvent: false });
    }
  }

  private async load(): Promise<void> {
    this.error.set('');
    try { this.accounts.set(await this.money.accounts()); }
    catch { this.error.set('The money accounts could not be loaded.'); }
    finally { this.loaded.set(true); }
  }
}
