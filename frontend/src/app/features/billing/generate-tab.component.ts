import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ApiError, Estate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { businessDate, businessYear } from '../../core/business-time';
import { DialogService } from '../../shared/dialog.service';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BILLING_FLAGS, BillingPreview, BillingPreviewLine, BillingService, defaultBillingYear, MONTHS, NO_RECENT_PAYMENT } from './billing.service';
import { RunDialogComponent } from './run-dialog.component';
import { EstatePickerComponent } from '../../shared/estate-picker.component';

const PAGE = 15;
const FLAG_CLASS: Record<string, string> = {
  'Credit carried': 'bg-green-50 text-green-800', 'Paid nothing': 'bg-amber-50 text-amber-800', 'New customer': 'bg-blue-50 text-blue-800', 'Missing bills': 'bg-red-50 text-red-800',
  'No payment 12 months': 'bg-rose-100 text-rose-900'
};

/**
 * M13 generate a year: the server's preview of every regular customer the year still needs (new rows with their brought-forward,
 * or missing bill lines), with flags to check, then one confirmed Generate. Re-running only fills gaps.
 */
@Component({
  selector: 'app-billing-generate-tab', imports: [DecimalPipe, RecordsPagerComponent, RunDialogComponent, EstatePickerComponent],
  host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-28 text-xs">Year
        <select class="mt-0.5" [value]="year()" (change)="setYear(+$any($event.target).value)">
          @for (y of years; track y) { <option [value]="y">{{ y }}</option> }
        </select>
      </label>
      <div class="w-64 text-xs">Estate
        <app-estate-picker class="mt-0.5" [estates]="estates()" [value]="estateId()" allLabel="All estates" (picked)="setEstate($event)" />
      </div>
      <label class="w-44 text-xs">Show
        <select class="mt-0.5" (change)="setFlag($any($event.target).value)">
          <option value="">All customers</option>
          @for (f of flags; track f) { <option [value]="f">{{ f }}</option> }
        </select>
      </label>
      <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
      @if (canGenerate()) {
        <label class="flex h-10 max-w-md items-center gap-2 rounded-md border px-2 text-xs leading-tight" [class]="excludeUnpaid() ? 'border-rose-400 bg-rose-50 text-rose-900' : 'border-slate-300 bg-white text-slate-700'"
          title="Customers who owe and paid nothing in the 12 months up to today get no row or bills and are set InActive. Reactivate them later from Runs or Customers.">
          <input type="checkbox" class="h-4 w-4 shrink-0" [checked]="excludeUnpaid()" [disabled]="busy()" (change)="setExclude($any($event.target).checked)" />
          <span>Exclude customers with no payment in 12 months who owe (they become InActive)</span>
        </label>
      }
      @if (canGenerate()) {
        <button type="button" class="primary ml-auto" [disabled]="loading() || busy() || !preview()?.total" (click)="generate()">
          {{ busy() ? 'Generating…' : 'Generate ' + year() }}</button>
      }
    </div>
    <p class="shrink-0 px-4 pb-2 text-xs text-slate-600">Rollover uses active customers on the {{ year() - 1 }} list. New customer registration continues normally in the current year. Previous years are read-only.</p>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Billing preview">
      @if (preview(); as p) {
        <div class="flex flex-wrap items-center gap-x-6 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm">
          <span>Customers: <strong class="tabular-nums">{{ p.customers | number }}</strong></span>
          <span>Bills to add: <strong class="tabular-nums">{{ p.billLines | number }}</strong></span>
          <span>Total brought forward: <strong class="tabular-nums">{{ p.totalBf | number: '1.2-2' }}</strong></span>
          @if (p.toInactivate) { <span class="rounded bg-rose-600 px-1.5 py-0.5 text-xs font-semibold text-white">To be made inactive: {{ p.toInactivate | number }}</span> }
          @for (f of flags; track f) {
            @if (p.flagCounts[f]) { <span class="rounded px-1.5 py-0.5 text-xs {{ flagClass[f] }}">{{ f }}: {{ p.flagCounts[f] }}</span> }
          }
        </div>
      }
      @if (notice()) { <p class="border-b border-green-200 bg-green-50 px-3 py-2 text-sm text-green-900" role="status">{{ notice() }}</p> }
      <app-records-pager [loaded]="items().length" [total]="preview()?.total ?? null" [hasMore]="items().length < (preview()?.total ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Billing preview table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Working out {{ year() }}…</p>
        } @else if (items().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">Nothing to generate for {{ year() }} among eligible previous-year members and existing rows with missing bills.</p>
        } @else {
          <table class="w-full min-w-[1080px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="w-28 px-3 py-2">Account</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Estate · house</th>
                <th scope="col" class="w-24 px-3 py-2 text-right">Charges</th><th scope="col" class="w-28 px-3 py-2 text-right">Prev. B/F</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Prev. received</th><th scope="col" class="w-28 px-3 py-2 text-right">New B/F</th>
                <th scope="col" class="w-20 px-3 py-2">From</th><th scope="col" class="w-16 px-3 py-2 text-right">Bills</th><th scope="col" class="w-40 px-3 py-2">Check</th>
              </tr>
            </thead>
            <tbody>
              @for (l of items(); track l.account) {
                <tr class="border-t border-slate-100" [class.bg-rose-50]="excluded(l)" [attr.title]="excluded(l) ? 'Left out of ' + year() + ' and set InActive' : null">
                  <td class="whitespace-nowrap px-3 py-2 font-semibold">{{ l.account }}</td>
                  <td class="max-w-0 truncate px-3 py-2" [title]="l.name">{{ l.name }}</td>
                  <td class="max-w-0 truncate px-3 py-2">{{ l.estateName || '-' }} · {{ l.houseNo || '-' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ l.charges | number: '1.2-2' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ l.previousBf === null ? '-' : (l.previousBf | number: '1.2-2') }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ l.previousReceived === null ? '-' : (l.previousReceived | number: '1.2-2') }}</td>
                  <td class="px-3 py-2 text-right font-semibold tabular-nums" [class.text-green-800]="l.newBf < 0">{{ l.newBf | number: '1.2-2' }}</td>
                  <td class="whitespace-nowrap px-3 py-2">{{ months[l.startingMonth - 1] }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ excluded(l) ? '-' : l.billLines }}</td>
                  <td class="px-3 py-2">@for (f of l.flags; track f) { <span class="mr-1 whitespace-nowrap rounded px-1.5 py-0.5 text-xs {{ flagClass[f] }}">{{ f }}</span> }</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-billing-run-dialog [open]="runOpen()" [runId]="runId()" (closed)="runOpen.set(false)" />
  `
})
export class GenerateTabComponent implements OnInit {
  private readonly billing = inject(BillingService);
  private readonly auth = inject(AuthService);
  private readonly dialogs = inject(DialogService);
  readonly flags = BILLING_FLAGS;
  readonly flagClass = FLAG_CLASS;
  readonly months = MONTHS;
  private readonly today = new Date(businessDate() + 'T12:00:00');
  private readonly thisYear = this.today.getFullYear();
  readonly years = [this.thisYear, this.thisYear + 1];
  readonly canGenerate = computed(() => this.auth.can('billing.generate') && this.year() >= businessYear());
  readonly year = signal(defaultBillingYear(this.today));
  readonly estateId = signal<number | null>(null);
  readonly flag = signal('');
  readonly excludeUnpaid = signal(false);
  readonly estates = signal<Estate[]>([]);
  readonly preview = signal<BillingPreview | null>(null);
  readonly items = signal<BillingPreviewLine[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly runOpen = signal(false);
  readonly runId = signal<number | null>(null);
  private request = 0;

  ngOnInit(): void {
    void this.billing.estateOptions().then(e => this.estates.set(e), () => this.estates.set([]));
    void this.reload();
  }

  setYear(y: number): void { this.year.set(y); this.notice.set(''); void this.reload(); }
  setEstate(id: number | null): void { this.estateId.set(id); void this.reload(); }
  setFlag(v: string): void { this.flag.set(v); void this.reload(); }
  setExclude(on: boolean): void { this.excludeUnpaid.set(on); this.notice.set(''); void this.reload(); }
  /** Left out of the year and set InActive by this run (box ticked). */
  excluded(l: BillingPreviewLine): boolean { return this.excludeUnpaid() && l.flags.includes(NO_RECENT_PAYMENT); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  async generate(): Promise<void> {
    const p = this.preview(); if (!p || this.busy()) return;
    if (p.year < businessYear()) { this.error.set('Previous billing years are read-only.'); return; }
    const scope = this.estateId() !== null || this.flag() ? ' The filters only change the list: every customer the year needs is generated.' : '';
    const exclude = this.excludeUnpaid();
    const inactive = exclude ? ' Customers with no payment in 12 months who owe (all estates) will be set InActive and get no ' + p.year + ' bills.' : '';
    const ok = await this.dialogs.confirm(`Generate ${p.year}?`,
      `This adds the ${p.year} rows and bills the preview lists for all estates. Nothing is removed; running it again only fills gaps.${inactive}${scope}`,
      `Generate ${p.year}`, 'Not now');
    if (!ok) return;
    this.busy.set(true); this.error.set(''); this.notice.set('');
    try {
      const run = await this.billing.generate(p.year, exclude);
      this.notice.set(`${run.year} generated: ${run.customers} customers, ${run.rowsCreated} new rows, ${run.billLines} bills.` + (run.inactivated ? ` ${run.inactivated} made inactive.` : ''));
      this.runId.set(run.id); this.runOpen.set(true);
      await this.reload();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.detail || failure?.message || 'The year could not be generated.');
    } finally { this.busy.set(false); }
  }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.preview.set(null); }
    try {
      const page = await this.billing.preview(this.year(), this.estateId(), this.flag(), skip, PAGE, this.excludeUnpaid());
      if (ticket !== this.request) return;
      this.preview.set(page);
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.account === i.account))]);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'The preview could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
