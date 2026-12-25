import { DatePipe } from '@angular/common';
import { Component, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ColumnDirective, ColumnsDirective, GridComponent, ReorderService, ResizeService } from '@syncfusion/ej2-angular-grids';
import { ApiError, AutomationLogEntry, AutomationLogPage } from '../../api';
import { AuthService } from '../../core/auth.service';
import { businessDate } from '../../core/business-time';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BillingService } from '../billing/billing.service';
import { StatementExcelService } from '../billing/statement-excel.service';
import { reportSheet } from '../billing/statement-workbook';
import { AutomationLogQuery, AutomationService } from './automation.service';

const PAGE = 15;
const KINDS = [{ value: '', label: 'All' }, { value: 'numbers', label: 'Numbers' }, { value: 'account-sms', label: 'Account SMS' }, { value: 'reminder', label: 'Reminders' },
  { value: 'intake', label: 'Payments received' }, { value: 'pull', label: 'Pull' }, { value: 'match', label: 'Matching' }, { value: 'receipt', label: 'Receipts' }];
const kindLabel = (kind: string) => KINDS.find(k => k.value === kind)?.label ?? kind;
/** Times are stored in UTC and shown in EAT. */
const eat = (utc: string) => new Date(utc.endsWith('Z') ? utc : utc + 'Z');

/** M21: every automatic action — who it happened to, when, and how it ended (done, skipped, failed). */
@Component({
  selector: 'app-automation-log', host: { class: 'workspace-screen' },
  imports: [DatePipe, ReactiveFormsModule, IconComponent, RecordsPagerComponent, GridComponent, ColumnsDirective, ColumnDirective],
  providers: [ReorderService, ResizeService],
  template: `
    <header class="shrink-0 px-4 pt-4 pb-2">
      <h1 class="mb-2 flex items-center gap-2 text-lg font-semibold"><app-icon name="settings" class="h-6 w-6 text-blue-700" />Automation log</h1>
      <form class="flex flex-wrap items-end gap-2" [formGroup]="filters" (ngSubmit)="reload()">
        <label class="w-40 text-xs">From<input type="date" class="mt-1" formControlName="from" (change)="reload()" /></label>
        <label class="w-40 text-xs">To<input type="date" class="mt-1" formControlName="to" (change)="reload()" /></label>
        <label class="w-36 text-xs">Kind<select class="mt-1" formControlName="kind" (change)="reload()">
          @for (k of kinds; track k.value) { <option [value]="k.value">{{ k.label }}</option> }
        </select></label>
        <label class="min-w-20 flex-[0.5_1_0%] text-xs">Search<input type="search" class="mt-1" formControlName="search" maxlength="100" placeholder="Account, customer, phone or message" (input)="searchChanged()" /></label>
        <button type="submit" class="secondary" [disabled]="loading() || exporting()">Refresh</button>
        <button type="button" class="secondary" [disabled]="loading() || exporting() || !page()?.total" (click)="exportExcel()">{{ exporting() ? 'Exporting…' : 'Excel' }}</button>
      </form>
      @if (filters.invalid) { <p role="alert" class="mt-2 text-sm text-red-800">Choose a from date on or before the to date.</p> }
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Automation log">
      <app-records-pager [loaded]="items().length" [total]="page()?.total ?? null" [hasMore]="items().length < (page()?.total ?? 0)" [busy]="loading()" (more)="more()" />
      @if (error()) { <p role="alert" class="shrink-0 px-3 py-2 text-sm text-red-800">{{ error() }}</p> }
      <div class="min-h-0 flex-1 overflow-hidden" [attr.aria-busy]="loading()">
        <ejs-grid class="billing-grid" height="100%" [dataSource]="items()" [allowReordering]="true" [allowResizing]="true" [enableStickyHeader]="true"
          [enableHover]="true" gridLines="Both" rowHeight="32">
          <e-columns>
            <e-column field="id" [isPrimaryKey]="true" [visible]="false"></e-column>
            <e-column field="recordedUtc" headerText="Time (EAT)" width="150"><ng-template #template let-r>{{ time(r.recordedUtc) | date: 'dd MMM yyyy HH:mm' : '+0300' }}</ng-template></e-column>
            <e-column field="kind" headerText="Kind" width="115"><ng-template #template let-r>{{ kindName(r.kind) }}</ng-template></e-column>
            <e-column field="status" headerText="Status" width="95"><ng-template #template let-r>
              <span class="rounded-full px-2 py-0.5 text-xs" [class]="statusClass(r.status)">{{ r.status }}</span></ng-template></e-column>
            <e-column field="account" headerText="Account" width="115"><ng-template #template let-r>{{ r.account || '-' }}</ng-template></e-column>
            <e-column field="customerName" headerText="Customer" width="180" clipMode="EllipsisWithTooltip"><ng-template #template let-r>{{ r.customerName || '-' }}</ng-template></e-column>
            <e-column field="phone" headerText="Phone" width="125"><ng-template #template let-r>{{ r.phone || '-' }}</ng-template></e-column>
            <e-column field="reference" headerText="Reference" width="140" clipMode="EllipsisWithTooltip"><ng-template #template let-r>{{ r.reference || '-' }}</ng-template></e-column>
            <e-column field="message" headerText="Message" width="360" clipMode="EllipsisWithTooltip"></e-column>
          </e-columns>
          <ng-template #emptyRecordTemplate><span role="status">{{ loading() ? 'Loading…' : error() ? 'The log could not be loaded.' : 'Nothing was done automatically in these dates.' }}</span></ng-template>
        </ejs-grid>
      </div>
    </section>`
})
export class AutomationLogComponent implements OnInit, OnDestroy {
  private readonly automation = inject(AutomationService);
  private readonly billing = inject(BillingService);
  private readonly excel = inject(StatementExcelService);
  private readonly auth = inject(AuthService);
  readonly kinds = KINDS;
  readonly kindName = kindLabel;
  readonly time = eat;
  readonly filters = new FormGroup({
    from: new FormControl(businessDate(), { nonNullable: true, validators: Validators.required }),
    to: new FormControl(businessDate(), { nonNullable: true, validators: Validators.required }),
    kind: new FormControl('', { nonNullable: true }),
    search: new FormControl('', { nonNullable: true, validators: Validators.maxLength(100) })
  }, { validators: g => (g.value.from && g.value.to && g.value.from > g.value.to ? { order: true } : null) });
  readonly page = signal<AutomationLogPage | null>(null);
  readonly items = signal<AutomationLogEntry[]>([]);
  readonly loading = signal(false);
  readonly exporting = signal(false);
  readonly error = signal('');
  private request = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { ++this.request; clearTimeout(this.timer); }

  statusClass(status: string): string {
    return status === 'done' ? 'bg-green-50 text-green-700' : status === 'failed' ? 'bg-red-50 text-red-700' : 'bg-amber-50 text-amber-800';
  }

  private query(skip: number, take = PAGE): AutomationLogQuery { const f = this.filters.getRawValue(); return { ...f, skip, take }; }

  searchChanged(): void { clearTimeout(this.timer); this.timer = setTimeout(() => void this.reload(), 300); }

  async reload(): Promise<void> { this.items.set([]); this.page.set(null); await this.load(0); }
  async more(): Promise<void> { await this.load(this.items().length); }

  private async load(skip: number): Promise<void> {
    if (this.filters.invalid) return;
    const ticket = ++this.request; this.loading.set(true); this.error.set('');
    try {
      const page = await this.automation.log(this.query(skip));
      if (ticket !== this.request) return;
      this.page.set(page); this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items]);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? error.detail || error.message : 'The automation log could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }

  /** The complete filtered log (up to 5,000 rows), built in the browser. */
  async exportExcel(): Promise<void> {
    if (this.exporting() || !this.page()?.total) return;
    this.exporting.set(true); this.error.set('');
    try {
      const rows: AutomationLogEntry[] = [];
      for (let skip = 0; skip < 5000; skip += 100) {
        const page = await this.automation.log(this.query(skip, 100));
        rows.push(...page.items);
        if (rows.length >= page.total || page.items.length === 0) break;
      }
      const f = this.filters.getRawValue();
      // The billing print header needs billing.read; this screen needs only settings.read, so fall back to the company name.
      const tenant = this.auth.session()?.tenant.name ?? '';
      const plain = { name: tenant, address: '', contact: '', email: '', footer1: '', footer2: '' };
      const header = this.auth.can('billing.read') ? await this.billing.printHeader().catch(() => plain) : plain;
      const format = new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Nairobi', dateStyle: 'medium', timeStyle: 'short' });
      const sheet = reportSheet('Automation log', header, `${f.from} to ${f.to} · ${kindLabel(f.kind)}${f.search.trim() ? ' · "' + f.search.trim() + '"' : ''}`,
        ['Time (EAT)', 'Kind', 'Status', 'Account', 'Customer', 'Phone', 'Reference', 'Message'],
        rows.map(r => [format.format(eat(r.recordedUtc)), kindLabel(r.kind), r.status, r.account ?? '', r.customerName ?? '', r.phone ?? '', r.reference ?? '', r.message]),
        [], [20, 14, 10, 14, 26, 15, 18, 60], undefined, 'Automatic actions recorded by the system. Times are East Africa Time.');
      this.excel.download(await this.excel.render({ worksheets: [sheet] }, `automation-log-${f.from}-${f.to}`));
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : error instanceof Error ? error.message : 'The Excel file could not be created.');
    } finally { this.exporting.set(false); }
  }
}
