import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { isoDate } from '../accounts/accounts.service';
import { KIND_LABEL, MoneyAccount, MoneyMovement, MoneyService } from './money.service';

const PAGE = 15;

/**
 * M12 money account: new bank account, or an existing account's details and the money that moved in and out of it.
 * Petty cash and Mobile money are built in: their name and active flag are fixed; their opening balance can be set.
 */
@Component({
  selector: 'app-money-account-dialog', imports: [ReactiveFormsModule, DialogComponent, RecordsPagerComponent, DecimalPipe, DatePipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="cancel()" [title]="title()" [wide]="accountId() !== null"
      [description]="account() ? kindLabel() + ' · balance ' + (account()!.balance | number: '1.2-2') : 'Bank accounts are used for Bank transfer payments.'">
      <form id="money-account-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        <label class="sm:col-span-2">Account name<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" formControlName="name" maxlength="60" autocomplete="off" [readOnly]="builtIn() || !canWrite() || busy()"
            [attr.aria-invalid]="invalid('name')" data-dialog-initial-focus />
        </label>
        @if (!builtIn()) {
          <label>Bank<span class="font-normal text-slate-500"> (optional)</span>
            <input class="mt-1" formControlName="bankName" maxlength="60" autocomplete="off" [readOnly]="!canWrite() || busy()" />
          </label>
          <label>Account number<span class="font-normal text-slate-500"> (optional)</span>
            <input class="mt-1" formControlName="accountNumber" maxlength="40" autocomplete="off" [readOnly]="!canWrite() || busy()" />
          </label>
        }
        <label>Opening balance<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="number" inputmode="decimal" step="0.01" formControlName="openingBalance"
            [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('openingBalance')" />
        </label>
        <label>Opening date<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" type="date" formControlName="openingDate" [max]="today" min="2000-01-01"
            [readOnly]="!canWrite() || busy()" [attr.aria-invalid]="invalid('openingDate')" />
        </label>
        @if (!builtIn()) {
          <label class="flex items-center gap-2 font-normal sm:col-span-2">
            <input type="checkbox" class="!w-auto" formControlName="active" />Active (can be chosen for Bank transfer payments)
          </label>
        }
        @if (submitted() && form.invalid) { <p class="field-error sm:col-span-2" role="alert">Enter the account name, an opening balance and an opening date not in the future.</p> }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="closed.emit()">Close and refresh</button> }
          </div>
        }
      </form>

      @if (accountId() !== null) {
        <section class="mt-4 flex max-h-80 min-h-0 flex-col overflow-hidden rounded-md border border-slate-300" aria-label="Money in and out">
          <app-records-pager [loaded]="movements().length" [total]="movementsError() ? null : movementTotal()" [hasMore]="movements().length < movementTotal()"
            [busy]="movementsLoading()" (more)="loadMovements(false)" />
          <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0">
            @if (movementsError()) {
              <p class="p-6 text-center text-sm text-red-800" role="alert">{{ movementsError() }}</p>
            } @else if (movementsLoading() && movements().length === 0) {
              <p class="p-6 text-center text-sm text-slate-500" role="status">Loading…</p>
            } @else if (movements().length === 0) {
              <p class="p-6 text-center text-sm text-slate-500">No money has moved in or out of this account yet.</p>
            } @else {
              <table class="w-full min-w-[560px] border-collapse text-sm">
                <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
                  <tr>
                    <th scope="col" class="w-28 px-3 py-2">Date</th><th scope="col" class="px-3 py-2">Details</th>
                    <th scope="col" class="w-28 px-3 py-2 text-right">In</th><th scope="col" class="w-28 px-3 py-2 text-right">Out</th>
                    <th scope="col" class="w-32 px-3 py-2 text-right">Balance</th>
                  </tr>
                </thead>
                <tbody>
                  @for (m of movements(); track m.id) {
                    <tr class="border-t border-slate-100">
                      <td class="whitespace-nowrap px-3 py-2">{{ m.date | date: 'dd MMM yyyy' }}</td>
                      <td class="max-w-0 truncate px-3 py-2" [title]="m.description + ' · ' + m.username">{{ m.description }}</td>
                      <td class="px-3 py-2 text-right tabular-nums text-green-800">{{ m.in ? (m.in | number: '1.2-2') : '' }}</td>
                      <td class="px-3 py-2 text-right tabular-nums text-red-700">{{ m.out ? (m.out | number: '1.2-2') : '' }}</td>
                      <td class="px-3 py-2 text-right font-semibold tabular-nums" [class.text-red-700]="m.balance < 0">{{ m.balance | number: '1.2-2' }}</td>
                    </tr>
                  }
                  @if (movements().length >= movementTotal()) {
                    <tr class="border-t border-slate-200 bg-slate-50 text-slate-600">
                      <td class="px-3 py-2">{{ account()?.openingDate | date: 'dd MMM yyyy' }}</td><td class="px-3 py-2" colspan="3">Opening balance</td>
                      <td class="px-3 py-2 text-right tabular-nums">{{ openingBalance() | number: '1.2-2' }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            }
          </div>
        </section>
      }
      <div dialog-actions>
        @if (canWrite()) {
          <button type="submit" form="money-account-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        } @else {
          <button type="button" class="primary" (click)="closed.emit()">Close</button>
        }
      </div>
    </app-dialog>`
})
export class MoneyAccountDialogComponent {
  private readonly money = inject(MoneyService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly item = input<MoneyAccount | null>(null);
  readonly canWrite = input(false);
  readonly saved = output<MoneyAccount>();
  readonly closed = output<void>();
  readonly today = isoDate();
  readonly account = signal<MoneyAccount | null>(null);
  readonly accountId = computed(() => this.account()?.id ?? null);
  readonly builtIn = computed(() => { const a = this.account(); return a !== null && a.kind !== 'Bank'; });
  readonly kindLabel = computed(() => { const a = this.account(); return a ? KIND_LABEL[a.kind] : ''; });
  readonly title = computed(() => { const a = this.account(); return a ? a.name : 'New bank account'; });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly movements = signal<MoneyMovement[]>([]);
  readonly movementTotal = signal(0);
  readonly openingBalance = signal(0);
  readonly movementsLoading = signal(false);
  readonly movementsError = signal('');
  readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(/\S/)] }),
    bankName: new FormControl('', { nonNullable: true }),
    accountNumber: new FormControl('', { nonNullable: true }),
    openingBalance: new FormControl<number | null>(0, [Validators.required]),
    openingDate: new FormControl(isoDate(), { nonNullable: true, validators: [Validators.required] }),
    active: new FormControl(true, { nonNullable: true })
  });

  constructor() {
    effect(() => { if (this.open()) { const item = this.item(); untracked(() => this.load(item)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }

  private load(a: MoneyAccount | null): void {
    this.account.set(a);
    this.form.reset({
      name: a?.name ?? '', bankName: a?.bankName ?? '', accountNumber: a?.accountNumber ?? '', openingBalance: a?.openingBalance ?? 0,
      openingDate: a?.openingDate?.slice(0, 10) ?? isoDate(), active: a?.active ?? true
    });
    if (!this.canWrite() || (a !== null && a.kind !== 'Bank')) this.form.controls.active.disable(); else this.form.controls.active.enable();
    this.submitted.set(false); this.error.set(''); this.conflict.set(false);
    this.movements.set([]); this.movementTotal.set(0); this.movementsError.set('');
    if (a) void this.loadMovements(true);
  }

  async loadMovements(reset: boolean): Promise<void> {
    const id = this.accountId(); if (id === null || this.movementsLoading()) return;
    this.movementsLoading.set(true); this.movementsError.set('');
    try {
      const page = await this.money.movements(id, reset ? 0 : this.movements().length, PAGE);
      if (this.accountId() !== id) return;
      this.movements.set(reset ? page.items : [...this.movements(), ...page.items]);
      this.movementTotal.set(page.total); this.openingBalance.set(page.openingBalance);
    } catch (error) {
      this.movementsError.set(error instanceof ApiError && error.detail ? error.detail : 'The money in and out could not be loaded.');
    } finally { this.movementsLoading.set(false); }
  }

  async save(): Promise<void> {
    if (this.busy() || !this.canWrite() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    if (this.form.invalid) return;
    const v = this.form.getRawValue(), a = this.account();
    if (Math.round(v.openingBalance! * 100) / 100 !== v.openingBalance) { this.error.set('Opening balance: at most two decimal places.'); return; }
    const input = {
      name: v.name.trim(), bankName: v.bankName.trim() || null, accountNumber: v.accountNumber.trim() || null,
      openingBalance: v.openingBalance!, openingDate: v.openingDate, active: a !== null && a.kind !== 'Bank' ? true : v.active
    };
    this.busy.set(true);
    try {
      this.saved.emit(a === null ? await this.money.create(input) : await this.money.update(a.id, a.version, input));
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && a !== null);
      this.error.set(failure?.detail || failure?.message || 'The account could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.canWrite() && this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'The account has not been saved.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
