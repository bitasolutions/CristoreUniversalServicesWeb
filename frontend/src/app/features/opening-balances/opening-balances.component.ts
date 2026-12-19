import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { ApiError, BalanceRow, Estate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BalanceMode, OpeningBalanceDialogComponent } from './opening-balance-dialog.component';
import { OpeningBalancesService } from './opening-balances.service';

const PAGE = 15;

/** Port of the desktop GeneralList yearly balances grid (opening-balance and charges actions only). Server-side paging. */
@Component({
  selector: 'app-opening-balances', imports: [DecimalPipe, IconComponent, RecordsPagerComponent, OpeningBalanceDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="balance" class="h-6 w-6 text-blue-700" />Opening balances</h1>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        <label class="w-28"><span class="sr-only">Year</span>
          <select [value]="year() ?? ''" (change)="onYear($any($event.target).value)" [disabled]="years().length === 0">
            @for (y of years(); track y) { <option [value]="y">{{ y }}</option> }
          </select>
        </label>
        <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search balances</span>
          <input type="search" placeholder="Name, account or house code" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
        </label>
        <label class="w-52"><span class="sr-only">Estate</span>
          <select (change)="onEstate($any($event.target).value)">
            <option value="">All estates</option>
            @for (e of estates(); track e.id) { <option [value]="e.id" [selected]="estateId() === e.id">{{ e.code }} — {{ e.name }}</option> }
          </select>
        </label>
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Balances list">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Balances table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="start()">Try again</button>
          </div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading balances…</p>
        } @else if (year() === null) {
          <p class="p-10 text-center text-sm text-slate-500">There are no yearly balance rows yet.</p>
        } @else if (items().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="balance" class="h-10 w-10 text-slate-400" />
            <p>No {{ year() }} balances match the current search or estate. Clear or change them.</p>
          </div>
        } @else {
          <table class="w-full min-w-[980px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Estate</th>
                <th scope="col" class="px-3 py-2">House code</th><th scope="col" class="px-3 py-2 text-right">Charges</th>
                <th scope="col" class="px-3 py-2 text-right">Bal. forward</th><th scope="col" class="px-3 py-2 text-right">Opening bal.</th>
                <th scope="col" class="px-3 py-2 text-right">Current bal.</th><th scope="col" class="px-3 py-2 text-right">Paid</th>
                @if (canWrite()) { <th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th> }
              </tr>
            </thead>
            <tbody>
              @for (b of items(); track b.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ b.account }}</td>
                  <td class="max-w-56 truncate px-3 py-2" [title]="b.name ?? ''">{{ b.name ?? 'No customer record' }}</td>
                  <td class="max-w-40 truncate px-3 py-2" [title]="b.estateName ?? ''">{{ b.estateName || '-' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ b.houseCode || '-' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.charges | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.bf | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.openingBalance | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.cBalance | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ b.paid | number: '1.2-2' }}</td>
                  @if (canWrite()) {
                    <td class="whitespace-nowrap px-3 py-1 text-right">
                      @if (b.name !== null) {
                        <button type="button" class="row-action" (click)="edit(b, 'opening')" title="Correct opening balance"
                          [attr.aria-label]="'Opening balance for ' + b.account + ' ' + b.year"><app-icon name="opening" class="h-4 w-4" /></button>
                        <button type="button" class="row-action ml-1" (click)="edit(b, 'charges')" title="Correct charges"
                          [attr.aria-label]="'Charges for ' + b.account + ' ' + b.year"><app-icon name="charges" class="h-4 w-4" /></button>
                      }
                    </td>
                  }
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-opening-balance-dialog [open]="dialogOpen()" [mode]="mode()" [rowId]="selectedId()" (saved)="onSaved($event)" (closed)="dialogOpen.set(false)" />
  `
})
export class OpeningBalancesComponent implements OnInit, OnDestroy {
  private readonly auth = inject(AuthService);
  private readonly balances = inject(OpeningBalancesService);
  readonly canWrite = computed(() => this.auth.can('opening-balances.write'));
  readonly years = signal<number[]>([]);
  readonly year = signal<number | null>(null);
  readonly estates = signal<Estate[]>([]);
  readonly estateId = signal<number | null>(null);
  readonly items = signal<BalanceRow[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly search = signal('');
  readonly dialogOpen = signal(false);
  readonly mode = signal<BalanceMode>('opening');
  readonly selectedId = signal<number | null>(null);
  private request = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.start(); }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); }

  /** Loads the years (newest first, selected by default) and estate choices, then the first page. */
  async start(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try {
      const [years, estates] = await Promise.all([this.balances.years(), this.balances.estateOptions()]);
      this.years.set(years); this.estates.set(estates);
      if (this.year() === null || !years.includes(this.year()!)) this.year.set(years[0] ?? null);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Balances could not be loaded.');
      this.loading.set(false); return;
    }
    if (this.year() === null) { this.loading.set(false); return; }
    await this.reload();
  }

  onYear(value: string): void { this.year.set(Number(value)); void this.reload(); }
  onEstate(value: string): void { this.estateId.set(value ? Number(value) : null); void this.reload(); }
  onSearch(value: string): void {
    this.search.set(value);
    clearTimeout(this.searchTimer);
    this.searchTimer = setTimeout(() => void this.reload(), 300);
  }

  async reload(): Promise<void> { if (this.year() !== null) await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const year = this.year(); if (year === null) return;
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.balances.list(year, this.search(), this.estateId(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.message : 'Balances could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  edit(row: BalanceRow, mode: BalanceMode): void { this.mode.set(mode); this.selectedId.set(row.id); this.dialogOpen.set(true); }
  onSaved(row: BalanceRow): void { this.items.set(this.items().map(b => b.id === row.id ? row : b)); }
}
