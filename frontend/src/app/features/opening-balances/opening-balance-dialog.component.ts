import { DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ApiError, BalanceRow, BalanceSnapshot } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { OpeningBalancesService } from './opening-balances.service';
import { businessYear } from '../../core/business-time';

export type BalanceMode = 'opening' | 'charges';
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const twoDecimals = (control: AbstractControl): ValidationErrors | null =>
  control.value === null || Math.round(control.value * 100) / 100 === control.value ? null : { decimals: true };
const reasonRequired = (control: AbstractControl): ValidationErrors | null => (control.value ?? '').trim().length >= 5 ? null : { reason: true };
const snapshot = (r: BalanceRow): BalanceSnapshot => ({ charges: r.charges, bf: r.bf, openingBalance: r.openingBalance, cBalance: r.cBalance, paid: r.paid });

/** Port of desktop Frm/Invoices/CustomerOpeningBalance, both modes, for one balance year (owner decision), with a required reason. */
@Component({
  selector: 'app-opening-balance-dialog', imports: [ReactiveFormsModule, DialogComponent, DecimalPipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="cancel()"
      [title]="mode() === 'opening' ? 'Opening balance' : 'Charges'"
      [description]="row() ? (row()!.name ?? 'No customer record') + ' · ' + row()!.account + ' · year ' + row()!.year : ''">
      @if (loading()) {
        <p class="py-6 text-center text-sm text-slate-500" role="status">Loading the latest balance…</p>
      } @else if (row(); as r) {
        <form id="balance-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
          <dl class="grid grid-cols-2 gap-x-4 gap-y-1 rounded-md bg-slate-50 p-3 text-sm sm:col-span-2">
            <dt class="text-slate-500">Balance forward</dt><dd class="text-right tabular-nums">{{ r.bf | number: '1.2-2' }}</dd>
            <dt class="text-slate-500">Opening balance</dt><dd class="text-right tabular-nums">{{ r.openingBalance | number: '1.2-2' }}</dd>
            <dt class="text-slate-500">Current balance</dt><dd class="text-right tabular-nums">{{ r.cBalance | number: '1.2-2' }}</dd>
            <dt class="text-slate-500">Paid in months ({{ r.year }})</dt><dd class="text-right tabular-nums">{{ r.paid | number: '1.2-2' }}</dd>
          </dl>
          <label>Charges<input class="mt-1" type="number" inputmode="decimal" step="0.01" min="0.01" formControlName="charges" data-dialog-initial-focus [attr.aria-invalid]="invalid('charges')" /></label>
          @if (mode() === 'opening') {
            <label>Months for annual balance
              <span class="mt-1 flex gap-2">
                <select formControlName="months" aria-label="Months for annual balance">
                  <option [ngValue]="12">Full year (× 12)</option>
                  @for (m of monthNames; track m; let i = $index) { <option [ngValue]="i + 1">{{ m }} (× {{ i + 1 }})</option> }
                </select>
                <button type="button" class="secondary shrink-0 !px-2 !py-1 text-xs" [disabled]="busy()" (click)="calculate()">Calculate</button>
              </span>
            </label>
            <label>Annual balance<input class="mt-1" type="number" inputmode="decimal" step="0.01" formControlName="annual" [attr.aria-invalid]="invalid('annual')" /></label>
            <label>Balance forward<input class="mt-1" type="number" inputmode="decimal" step="0.01" formControlName="bf" [attr.aria-invalid]="invalid('bf')" /></label>
            <p class="field-help sm:col-span-2">
              New opening balance: <strong class="tabular-nums">{{ newOpening() === null ? '-' : (newOpening()! | number: '1.2-2') }}</strong> (annual + balance forward). Only the {{ r.year }} row changes.
              {{ statementNote() }}
            </p>
          } @else {
            <div class="text-sm">New current balance
              <p class="mt-2 text-right font-semibold tabular-nums">{{ newCBalance() === null ? '-' : (newCBalance()! | number: '1.2-2') }}</p>
            </div>
            <p class="field-help sm:col-span-2">
              Current balance = charges × 12 − (paid in months − balance forward), as in the desktop. Only the {{ r.year }} row changes.
              {{ r.year === r.lastYear ? "This is the account's latest year, so the customer's charge is also updated." : "The customer's charge is not changed because " + r.lastYear + ' is the latest year.' }}
            </p>
          }
          <label class="sm:col-span-2">Reason for the correction
            <textarea class="mt-1" rows="2" formControlName="reason" maxlength="500" [attr.aria-invalid]="invalid('reason')"></textarea>
          </label>
          @if (submitted() && form.invalid) {
            <p class="field-error sm:col-span-2" role="alert">
              Complete the highlighted entries: charges greater than 0{{ mode() === 'opening' ? ', annual balance and balance forward' : '' }} (2 decimals) and a reason of at least 5 characters.
            </p>
          }
          @if (error()) {
            <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-2">
              <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
              @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
            </div>
          }
        </form>
      } @else if (error()) {
        <p role="alert" class="error-notice">{{ error() }}</p>
      }
      <div dialog-actions>
        <button type="submit" form="balance-form" class="primary" [disabled]="busy() || conflict() || !row()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class OpeningBalanceDialogComponent {
  private readonly balances = inject(OpeningBalancesService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly mode = input<BalanceMode>('opening');
  readonly rowId = input<number | null>(null);
  readonly saved = output<BalanceRow>();
  readonly closed = output<void>();
  readonly monthNames = MONTHS;
  readonly row = signal<BalanceRow | null>(null);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);

  readonly form = new FormGroup({
    charges: new FormControl<number | null>(null, [Validators.required, Validators.min(0.01), twoDecimals]),
    months: new FormControl(12, { nonNullable: true }),
    annual: new FormControl<number | null>(null, [Validators.required, twoDecimals]),
    bf: new FormControl<number | null>(null, [Validators.required, twoDecimals]),
    reason: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(500), reasonRequired] })
  });
  private readonly values = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });
  readonly newOpening = computed(() => { const v = this.values(); return v.annual == null || v.bf == null ? null : Math.round((v.annual + v.bf) * 100) / 100; });
  readonly newCBalance = computed(() => {
    const v = this.values(); const r = this.row();
    return v.charges == null || !r ? null : Math.round((v.charges * 12 - (r.paid - r.bf)) * 100) / 100;
  });
  readonly statementNote = computed(() => {
    const r = this.row(); if (!r) return '';
    if (r.statementYear !== null && r.statementYear === r.year) return `The opening statement line (OB/${r.account}) amount is set to the new balance forward.`;
    if (r.statementYear !== null) return `The opening statement line belongs to ${r.statementYear} and is not changed.`;
    return r.year === r.firstYear ? `An opening statement line OB/${r.account} is created with the new balance forward.` : 'No opening statement line is created because this is not the first balance year.';
  });

  constructor() {
    effect(() => { if (this.open()) { const id = this.rowId(); const mode = this.mode(); untracked(() => void this.load(id, mode)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  /** Desktop helper: annual balance = charges × month number (or × 12). */
  calculate(): void {
    const v = this.form.getRawValue(); if (v.charges == null) return;
    this.form.controls.annual.setValue(Math.round(v.charges * v.months * 100) / 100); this.form.controls.annual.markAsDirty();
  }

  /** Always loads the latest row (with its statement line and year range) before editing. */
  private async load(id: number | null, mode: BalanceMode): Promise<void> {
    this.error.set(''); this.conflict.set(false); this.submitted.set(false); this.row.set(null);
    if (id === null) return;
    this.loading.set(true);
    try { this.fill(await this.balances.get(id), mode); }
    catch (error) { this.error.set(error instanceof ApiError && error.status === 404 ? 'This balance row is no longer available.' : error instanceof ApiError ? error.message : 'The balance could not be loaded.'); }
    finally { this.loading.set(false); }
  }

  private fill(r: BalanceRow, mode: BalanceMode): void {
    this.row.set(r);
    this.form.reset({ charges: r.charges, months: 12, annual: r.cBalance, bf: r.bf, reason: '' });
    this.form.enable();
    const opening = mode === 'opening';
    if (!opening) for (const name of ['annual', 'bf', 'months'] as const) this.form.controls[name].disable();
    if (r.name === null) { this.form.disable(); this.error.set('This balance row has no customer record and cannot be corrected here.'); }
  }

  async save(): Promise<void> {
    const r = this.row();
    if (this.busy() || this.conflict() || !r) return;
    if (r.year < businessYear()) { this.error.set('Previous billing years are read-only.'); return; }
    this.submitted.set(true); this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    this.busy.set(true);
    try {
      const result = this.mode() === 'opening'
        ? await this.balances.changeOpening(r.id, snapshot(r), v.annual!, v.bf!, v.charges!, v.reason.trim())
        : await this.balances.changeCharges(r.id, snapshot(r), v.charges!, v.reason.trim());
      this.saved.emit(result);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && /changed since/i.test(failure.detail));
      this.error.set(failure?.detail || failure?.message || 'The balance could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    const r = this.row(); if (!r || this.busy()) return;
    this.busy.set(true);
    try {
      this.conflict.set(false);
      this.fill(await this.balances.get(r.id), this.mode());
      this.error.set('The latest saved values are shown. Enter your correction again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError && error.status === 404 ? 'This balance row is no longer available.' : error instanceof ApiError ? error.message : 'The balance could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved correction will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
