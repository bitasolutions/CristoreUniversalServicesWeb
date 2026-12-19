import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { MoneyAccountDialogComponent } from './money-account-dialog.component';
import { KIND_LABEL, MoneyAccount, MoneyService } from './money.service';

/** M12 money accounts: Petty cash, Mobile money and the bank accounts, with their balances. A row opens its details and movements. */
@Component({
  selector: 'app-money-accounts', imports: [DecimalPipe, IconComponent, RecordsPagerComponent, MoneyAccountDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="bank" class="h-6 w-6 text-blue-700" />Money accounts</h1>
      <p class="text-sm text-slate-600">Total <strong class="tabular-nums" [class.text-red-700]="total() < 0">{{ total() | number: '1.2-2' }}</strong></p>
      <div class="ml-auto flex gap-2">
        <button type="button" class="secondary" [disabled]="loading()" (click)="load()">Refresh</button>
        @if (canWrite()) { <button type="button" class="primary" (click)="openAccount(null)">New bank account</button> }
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Money accounts list">
      <app-records-pager [loaded]="items().length" [total]="loading() || error() ? null : items().length" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="load()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading…</p>
        } @else {
          <table class="w-full min-w-[640px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Name</th><th scope="col" class="w-32 px-3 py-2">Kind</th><th scope="col" class="px-3 py-2">Bank · number</th>
                <th scope="col" class="w-36 px-3 py-2 text-right">Balance</th><th scope="col" class="w-24 px-3 py-2">Status</th>
                <th scope="col" class="w-16 px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (a of items(); track a.id) {
                <tr class="cursor-pointer border-t border-slate-100 hover:bg-blue-50/60" (click)="openAccount(a)">
                  <td class="px-3 py-2 font-semibold">{{ a.name }}</td>
                  <td class="px-3 py-2">{{ kindLabel[a.kind] }}</td>
                  <td class="px-3 py-2 text-slate-600">{{ bankLine(a) }}</td>
                  <td class="px-3 py-2 text-right font-semibold tabular-nums" [class.text-red-700]="a.balance < 0">{{ a.balance | number: '1.2-2' }}</td>
                  <td class="px-3 py-2"><span class="rounded px-1.5 py-0.5 text-xs" [class]="a.active ? 'bg-green-50 text-green-800' : 'bg-slate-100 text-slate-600'">{{ a.active ? 'Active' : 'Inactive' }}</span></td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="$event.stopPropagation(); openAccount(a)" title="Open" [attr.aria-label]="'Open ' + a.name">
                      <app-icon name="view" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-money-account-dialog [open]="dialogOpen()" [item]="selected()" [canWrite]="canWrite()" (saved)="load()" (closed)="dialogOpen.set(false)" />
  `
})
export class MoneyAccountsComponent {
  private readonly auth = inject(AuthService);
  private readonly money = inject(MoneyService);
  readonly kindLabel = KIND_LABEL;
  readonly canWrite = computed(() => this.auth.can('accounts.write'));
  readonly items = signal<MoneyAccount[]>([]);
  readonly total = computed(() => this.items().filter(a => a.active).reduce((sum, a) => sum + a.balance, 0));
  readonly loading = signal(false);
  readonly error = signal('');
  readonly dialogOpen = signal(false);
  readonly selected = signal<MoneyAccount | null>(null);

  constructor() { void this.load(); }

  bankLine(a: MoneyAccount): string { return a.kind === 'Bank' ? [a.bankName, a.accountNumber].filter(x => !!x).join(' · ') || '-' : '-'; }
  openAccount(a: MoneyAccount | null): void { this.selected.set(a); this.dialogOpen.set(true); }

  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try { this.items.set(await this.money.accounts()); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The money accounts could not be loaded.'); }
    finally { this.loading.set(false); }
  }
}
