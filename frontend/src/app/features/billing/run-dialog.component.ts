import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, OnDestroy, output, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { DialogComponent } from '../../shared/dialog.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BillingRun, BillingRunInactiveLine, BillingRunLine, BillingService, MONTHS } from './billing.service';

const PAGE = 15;

/** M13 one billing run: its totals and, per customer, the row and bills it added with the figures the brought-forward came from. */
@Component({
  selector: 'app-billing-run-dialog', imports: [DialogComponent, RecordsPagerComponent, DecimalPipe, DatePipe],
  template: `
    <app-dialog [open]="open()" [busy]="false" [extraWide]="true" (dismissed)="closed.emit()" [title]="run() ? 'Billing run · ' + run()!.year : 'Billing run'"
      [description]="run() ? 'By ' + run()!.username + ' · ' + (run()!.recordedUtc + 'Z' | date: 'dd MMM yyyy HH:mm') : ''">
      @if (run(); as r) {
        <div class="mb-3 flex flex-wrap gap-x-6 gap-y-1 rounded-md border border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <span>Customers: <strong>{{ r.customers | number }}</strong></span><span>New rows: <strong>{{ r.rowsCreated | number }}</strong></span>
          <span>Bills: <strong>{{ r.billLines | number }}</strong></span><span>Total B/F: <strong class="tabular-nums">{{ r.totalBf | number: '1.2-2' }}</strong></span>
        </div>
      }
      @if (run()?.inactivated) {
        <section class="mb-3 overflow-hidden rounded-md border border-rose-300" aria-label="Customers made inactive">
          <h3 class="border-b border-rose-200 bg-rose-50 px-3 py-1.5 text-sm font-semibold text-rose-900">Made inactive ({{ run()!.inactivated | number }}) · no payment in 12 months and owing</h3>
          @if (inactiveError()) { <p class="px-3 py-2 text-sm text-red-800" role="alert">{{ inactiveError() }}</p> }
          @if (inactiveNotice()) { <p class="px-3 py-2 text-sm text-green-900" role="status">{{ inactiveNotice() }}</p> }
          <div class="max-h-48 overflow-auto">
            <table class="w-full border-collapse text-sm">
              <thead class="sticky top-0 bg-slate-100 text-left text-xs font-semibold text-slate-600"><tr><th scope="col" class="px-3 py-1.5">Account</th><th scope="col" class="px-3 py-1.5">Name</th><th scope="col" class="px-3 py-1.5 text-right">B/F it would carry</th><th scope="col" class="px-3 py-1.5">Now</th><th scope="col" class="w-28 px-3 py-1.5"><span class="sr-only">Action</span></th></tr></thead>
              <tbody>
                @for (i of inactive(); track i.account) {
                  <tr class="border-t border-slate-100">
                    <td class="whitespace-nowrap px-3 py-1.5 font-semibold">{{ i.account }}</td>
                    <td class="max-w-48 truncate px-3 py-1.5" [title]="i.name">{{ i.name || '-' }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ i.newBf | number: '1.2-2' }}</td>
                    <td class="px-3 py-1.5 text-xs">@if (i.reactivatedUtc) { Reactivated {{ i.reactivatedUtc + 'Z' | date: 'dd MMM yyyy HH:mm' : '+0300' }} EAT by {{ i.reactivatedBy }} } @else { {{ i.status || 'Deleted' }} }</td>
                    <td class="px-3 py-1.5 text-right">@if (canReactivate() && i.customerId !== null && i.status === 'InActive') {
                      <button type="button" class="secondary border-emerald-400 bg-emerald-50 px-2 py-1 text-xs text-emerald-900 hover:bg-emerald-100" [disabled]="reactivating() !== null" [attr.aria-label]="'Reactivate ' + i.name" (click)="reactivate(i)">{{ reactivating() === i.customerId ? 'Reactivating…' : 'Reactivate' }}</button> }</td>
                  </tr>
                }
              </tbody>
            </table>
            @if (inactive().length < inactiveTotal()) { <button type="button" class="secondary m-2 px-2 py-1 text-xs" (click)="loadInactive(inactive().length)">Show more</button> }
          </div>
        </section>
      }
      <label class="mb-2 block text-xs">Search<input class="mt-0.5" type="search" placeholder="Account or name" maxlength="100" autocomplete="off" (input)="onSearch($any($event.target).value)" /></label>
      <div class="overflow-hidden rounded-md border border-slate-300">
        <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
        <div class="max-h-[50vh] overflow-auto">
          @if (error()) { <p class="p-4 text-sm text-red-800" role="alert">{{ error() }}</p> }
          @else if (loading() && items().length === 0) { <p class="p-6 text-center text-sm text-slate-500" role="status">Loading…</p> }
          @else if (items().length === 0) { <p class="p-6 text-center text-sm text-slate-500">No customers match.</p> }
          @else {
            <table class="w-full min-w-[980px] border-collapse text-sm">
              <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
                <tr><th scope="col" class="px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Row</th>
                  <th scope="col" class="px-3 py-2 text-right">Bills</th><th scope="col" class="px-3 py-2">From</th>
                  <th scope="col" class="px-3 py-2 text-right">Prev. charges</th><th scope="col" class="px-3 py-2 text-right">Prev. B/F</th>
                  <th scope="col" class="px-3 py-2 text-right">Prev. received</th><th scope="col" class="px-3 py-2 text-right">New B/F</th><th scope="col" class="px-3 py-2">Check</th></tr>
              </thead>
              <tbody>
                @for (l of items(); track l.account) {
                  <tr class="border-t border-slate-100">
                    <td class="whitespace-nowrap px-3 py-1.5 font-semibold">{{ l.account }}</td>
                    <td class="max-w-48 truncate px-3 py-1.5">{{ l.name }}</td>
                    <td class="whitespace-nowrap px-3 py-1.5">{{ l.rowCreated ? 'Added' : 'Existing' }} #{{ l.balanceId }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.billLines }}</td>
                    <td class="px-3 py-1.5">{{ months[l.startingMonth - 1] }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.previousCharges === null ? '-' : (l.previousCharges | number: '1.2-2') }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.previousBf === null ? '-' : (l.previousBf | number: '1.2-2') }}</td>
                    <td class="px-3 py-1.5 text-right tabular-nums">{{ l.previousReceived === null ? '-' : (l.previousReceived | number: '1.2-2') }}</td>
                    <td class="px-3 py-1.5 text-right font-semibold tabular-nums">{{ l.newBf | number: '1.2-2' }}</td>
                    <td class="px-3 py-1.5 text-xs">{{ l.flags }}</td>
                  </tr>
                }
              </tbody>
            </table>
          }
        </div>
      </div>
      <div dialog-actions><button type="button" class="cancel-button" (click)="closed.emit()" data-dialog-initial-focus>Close</button></div>
    </app-dialog>`
})
export class RunDialogComponent implements OnDestroy {
  private readonly billing = inject(BillingService);
  private readonly dialogs = inject(DialogService);
  private readonly auth = inject(AuthService);
  readonly canReactivate = computed(() => this.auth.can('customers.write'));
  readonly inactive = signal<BillingRunInactiveLine[]>([]);
  readonly inactiveTotal = signal(0);
  readonly inactiveError = signal('');
  readonly inactiveNotice = signal('');
  readonly reactivating = signal<number | null>(null);
  readonly open = input(false);
  readonly runId = input<number | null>(null);
  readonly closed = output<void>();
  readonly months = MONTHS;
  readonly run = signal<BillingRun | null>(null);
  readonly items = signal<BillingRunLine[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  private search = '';
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    effect(() => { if (this.open()) { this.runId(); untracked(() => { this.search = ''; this.run.set(null); this.inactive.set([]); this.inactiveTotal.set(0); this.inactiveNotice.set(''); this.inactiveError.set(''); void this.fetch(0); }); } });
  }
  ngOnDestroy(): void { clearTimeout(this.timer); }
  onSearch(value: string): void { clearTimeout(this.timer); this.timer = setTimeout(() => { this.search = value; void this.fetch(0); }, 300); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  async loadInactive(skip: number): Promise<void> {
    const id = this.runId(); if (id === null) return;
    if (skip === 0) { this.inactiveError.set(''); }
    try {
      const page = await this.billing.runInactive(id, skip, 50);
      if (this.runId() !== id) return;
      this.inactive.set(skip === 0 ? page.items : [...this.inactive(), ...page.items]);
      this.inactiveTotal.set(page.total);
    } catch (error) { this.inactiveError.set(error instanceof ApiError ? (error.detail || error.message) : 'The list could not be loaded.'); }
  }

  async reactivate(i: BillingRunInactiveLine): Promise<void> {
    if (i.customerId === null || this.reactivating() !== null) return;
    const ok = await this.dialogs.confirm(`Reactivate ${i.name || i.account}?`, 'They become Active and their missed year rows and bills are added.', 'Reactivate', 'Not now');
    if (!ok) return;
    this.reactivating.set(i.customerId); this.inactiveError.set(''); this.inactiveNotice.set('');
    try {
      const r = await this.billing.reactivate(i.customerId);
      this.inactiveNotice.set(`${i.name || i.account} is active again. ` + (r.yearsAdded.length ? `Added: ${r.yearsAdded.join(', ')}.` : 'No year rows were needed.'));
      await this.loadInactive(0);
    } catch (error) { this.inactiveError.set(error instanceof ApiError ? (error.detail || error.message) : 'The customer could not be reactivated.'); }
    finally { this.reactivating.set(null); }
  }

  private async fetch(skip: number): Promise<void> {
    const id = this.runId(); if (id === null) return;
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.billing.run(id, this.search, skip, PAGE);
      if (ticket !== this.request) return;
      if (skip === 0 && page.run.inactivated && (this.run()?.id !== page.run.id || !this.inactive().length)) void this.loadInactive(0);
      this.run.set(page.run);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'The run could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
