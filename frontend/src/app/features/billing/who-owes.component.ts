import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import {
  ColumnDirective,
  ColumnsDirective,
  GridComponent,
  GroupService,
  GroupSettingsModel,
  RecordDoubleClickEventArgs,
  ReorderService,
  ResizeService,
  SortEventArgs,
  SortService,
} from '@syncfusion/ej2-angular-grids';
import { ApiError, Estate } from '../../api';
import { businessYear } from '../../core/business-time';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { BillingService } from './billing.service';
import { CustomerStatementDialogComponent } from './customer-statement-dialog.component';
import { StatementExcelService } from './statement-excel.service';
import { debtReport } from './who-owes-pdf';
import { completeDebt, debtCutoff, debtPeriod, debtWorkbook } from './who-owes-workbook';
import { DebtFilters, DebtPage, DebtRow, WhoOwesService } from './who-owes.service';

@Component({
  selector: 'app-who-owes',
  host: { class: 'workspace-screen' },
  imports: [
    DecimalPipe,
    ReactiveFormsModule,
    EstatePickerComponent,
    IconComponent,
    RecordsPagerComponent,
    GridComponent,
    ColumnsDirective,
    ColumnDirective,
    PdfPreviewDialogComponent,
    CustomerStatementDialogComponent,
  ],
  providers: [SortService, ReorderService, ResizeService, GroupService],
  template: ` <header class="shrink-0 px-4 pt-4 pb-2">
      <h1 class="mb-2 flex items-center gap-2 text-lg font-semibold">
        <app-icon name="balance" class="h-6 w-6 text-blue-700" />Who owes and balances
      </h1>
      <form class="flex flex-wrap items-end gap-2" [formGroup]="filters" (ngSubmit)="reload()">
        <label class="w-24 text-xs"
          >Year<input
            type="number"
            class="mt-1"
            formControlName="year"
            min="2000"
            max="2100"
            step="1"
            [readOnly]="!!working()"
            (change)="reload()"
        /></label>
        <label class="w-56 text-xs"
          >Estate<app-estate-picker
            class="mt-1"
            [estates]="estates()"
            [value]="filters.controls.estateId.value"
            [loading]="optionsLoading()"
            [disabled]="!!working()"
            allLabel="All estates"
            (picked)="pickEstate($event)"
        /></label>
        <label class="w-36 text-xs"
          >Payment period<select
            class="mt-1"
            formControlName="period"
            [attr.disabled]="working() ? '' : null"
            (change)="reload()"
          >
            <option value="">All periods</option>
            <option value="1">Monthly</option>
            <option value="3">Quarterly</option>
            <option value="6">Half-yearly</option>
            <option value="12">Yearly</option>
          </select></label
        >
        <label class="w-36 text-xs"
          >Balance<select
            class="mt-1"
            formControlName="balance"
            [attr.disabled]="working() ? '' : null"
            (change)="reload()"
          >
            <option value="owing">Owing</option>
            <option value="clear">Clear / credit</option>
            <option value="all">All balances</option>
          </select></label
        >
        <label class="min-w-20 flex-[0.5_1_0%] text-xs"
          >Search<input
            type="search"
            class="mt-1"
            formControlName="search"
            maxlength="100"
            placeholder="Name, account, phone or house"
            [readOnly]="!!working()"
            (input)="searchChanged()"
        /></label>
        <label class="flex min-w-44 flex-[0.5_1_0%] items-center gap-2 whitespace-nowrap text-sm"
          ><input
            type="checkbox"
            class="h-4 w-4 shrink-0 p-0"
            [checked]="grouped()"
            [disabled]="!!working()"
            (change)="groupEstate($any($event.target).checked)"
          />Group by estate</label
        >
        <button type="submit" class="secondary" [disabled]="loading() || !!working()">
          Refresh
        </button>
        <button
          type="button"
          class="secondary"
          [disabled]="loading() || !!working() || !page()?.total || !filtersMatch()"
          (click)="output('excel')"
        >
          {{ working() === 'excel' ? 'Exporting…' : 'Excel' }}
        </button>
        <button
          type="button"
          class="primary"
          [disabled]="loading() || !!working() || !page()?.total || !filtersMatch()"
          (click)="output('print')"
        >
          {{ working() === 'print' ? 'Preparing…' : 'Print' }}
        </button>
      </form>
      @if (optionsError()) {
        <p role="alert" class="mt-2 text-sm text-red-800">
          {{ optionsError() }}
          <button
            class="secondary"
            type="button"
            [disabled]="optionsLoading()"
            (click)="loadEstates()"
          >
            Retry estates
          </button>
        </p>
      }
    </header>
    <section
      class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white"
      aria-label="Who owes report"
    >
      @if (page(); as p) {
        <div
          class="flex shrink-0 flex-wrap gap-x-5 gap-y-1 border-b border-slate-200 bg-slate-50 px-3 py-2 text-sm"
        >
          <strong>{{ p.year }} · Through {{ cutoff(p) }}</strong
          ><span
            >Owing: <strong>{{ p.totalOwing | number: '1.2-2' }}</strong></span
          ><span>Credit: {{ p.totalCredit | number: '1.2-2' }}</span
          ><span>Net balance: {{ p.totalBalance | number: '1.2-2' }}</span
          ><span>Paid: {{ p.totalPaid | number: '1.2-2' }}</span>
        </div>
      }
      <app-records-pager
        [loaded]="items().length"
        [total]="page()?.total ?? null"
        [hasMore]="items().length < (page()?.total ?? 0)"
        [busy]="loading() || !!working()"
        (more)="more()"
      />
      @if (error()) {
        <p role="alert" class="shrink-0 px-3 py-2 text-sm text-red-800">{{ error() }}</p>
      }
      <div
        class="min-h-0 flex-1 overflow-hidden"
        [attr.aria-busy]="loading()"
        [attr.inert]="working() ? '' : null"
      >
        <ejs-grid
          class="billing-grid"
          height="100%"
          [dataSource]="items()"
          [allowSorting]="true"
          [allowMultiSorting]="false"
          [allowReordering]="true"
          [allowResizing]="true"
          [allowGrouping]="true"
          [groupSettings]="groupSettings()"
          [enableStickyHeader]="true"
          [enableHover]="true"
          gridLines="Both"
          rowHeight="32"
          (actionComplete)="sorted($event)"
          (recordDoubleClick)="doubleClick($event)"
        >
          <e-columns>
            <e-column
              field="rowId"
              [isPrimaryKey]="true"
              [visible]="false"
              [allowSorting]="false"
              [allowGrouping]="false"
            ></e-column>
            <e-column field="name" headerText="Name" width="205" [allowGrouping]="false"
              ><ng-template #template let-r>{{ r.name }}</ng-template></e-column
            >
            <e-column field="estateName" headerText="Estate" width="145"
              ><ng-template #template let-r>{{ r.estateName || '-' }}</ng-template></e-column
            >
            <e-column
              field="houseNo"
              headerText="House"
              width="90"
              [allowGrouping]="false"
              [sortComparer]="houseOrder"
              ><ng-template #template let-r>{{ r.houseNo || '-' }}</ng-template></e-column
            >
            <e-column field="contact" headerText="Tel" width="120" [allowGrouping]="false"
              ><ng-template #template let-r>{{ r.contact || '-' }}</ng-template></e-column
            >
            <e-column field="paymentPeriod" headerText="Period" width="115" [allowGrouping]="false"
              ><ng-template #template let-r>{{
                periodName(r.paymentPeriod)
              }}</ng-template></e-column
            >
            <e-column
              field="startingMonth"
              headerText="Start month"
              width="100"
              [allowGrouping]="false"
            ></e-column>
            <e-column
              field="charges"
              headerText="Monthly charge"
              width="120"
              format="N2"
              textAlign="Right"
              [allowGrouping]="false"
            ></e-column>
            <e-column
              field="bf"
              headerText="B/F"
              width="115"
              format="N2"
              textAlign="Right"
              [allowGrouping]="false"
            ></e-column>
            <e-column
              field="paid"
              headerText="Paid"
              width="115"
              format="N2"
              textAlign="Right"
              [allowGrouping]="false"
            ></e-column>
            <e-column
              field="balance"
              headerText="Balance"
              width="120"
              format="N2"
              textAlign="Right"
              [allowGrouping]="false"
            ></e-column>
            <e-column
              headerText="Statement"
              width="90"
              [allowSorting]="false"
              [allowGrouping]="false"
              ><ng-template #template let-r
                ><button
                  type="button"
                  class="row-action"
                  title="Customer statement"
                  [attr.aria-label]="'Customer statement for ' + r.name"
                  (click)="show(r)"
                >
                  <app-icon name="view" class="h-4 w-4" /></button></ng-template
            ></e-column>
          </e-columns>
          <ng-template #emptyRecordTemplate
            ><span role="status">{{
              loading()
                ? 'Loading balances…'
                : error()
                  ? 'The report could not be loaded.'
                  : 'No balance rows match. Check the year, annual billing generation and filters.'
            }}</span></ng-template
          >
        </ejs-grid>
      </div>
    </section>
    <app-customer-statement-dialog
      [open]="shownAccount() !== null"
      [account]="shownAccount()"
      [initialYear]="shownYear()"
      (closed)="shownAccount.set(null)"
    />
    <app-pdf-preview-dialog
      [pdf]="pdf()"
      title="Who owes and balances"
      (closed)="pdf.set(null)"
    />`,
})
export class WhoOwesComponent implements OnInit, OnDestroy {
  private readonly reports = inject(WhoOwesService);
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  private readonly excel = inject(StatementExcelService);
  readonly filters = new FormGroup({
    year: new FormControl(businessYear(), {
      nonNullable: true,
      validators: [
        Validators.required,
        Validators.min(2000),
        Validators.max(2100),
        Validators.pattern(/^\d{4}$/),
      ],
    }),
    estateId: new FormControl<number | null>(null, Validators.min(1)),
    search: new FormControl('', { nonNullable: true, validators: Validators.maxLength(100) }),
    period: new FormControl('', {
      nonNullable: true,
      validators: Validators.pattern(/^(|1|3|6|12)$/),
    }),
    balance: new FormControl('owing', {
      nonNullable: true,
      validators: Validators.pattern(/^(owing|clear|all)$/),
    }),
  });
  readonly page = signal<DebtPage | null>(null);
  readonly items = signal<DebtRow[]>([]);
  readonly estates = signal<Estate[]>([]);
  readonly optionsLoading = signal(false);
  readonly optionsError = signal('');
  readonly loading = signal(false);
  readonly working = signal<'' | 'print' | 'excel'>('');
  readonly error = signal('');
  readonly grouped = signal(false);
  readonly groupSettings = computed<GroupSettingsModel>(() => ({
    columns: this.grouped() ? ['estateName'] : [],
    showDropArea: false,
    showGroupedColumn: true,
  }));
  readonly shownAccount = signal<string | null>(null);
  readonly shownYear = signal<number | null>(null);
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly cutoff = debtCutoff;
  readonly periodName = debtPeriod;
  readonly houseOrder = (a: unknown, b: unknown): number =>
    String(a ?? '').localeCompare(String(b ?? ''), 'en', { numeric: true, sensitivity: 'base' });
  private request = 0;
  private workRequest = 0;
  private optionsRequest = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;
  private sort = '';
  private descending = false;
  private loadedKey = '';
  ngOnInit(): void {
    void this.loadEstates();
    void this.reload();
  }
  ngOnDestroy(): void {
    ++this.request;
    ++this.workRequest;
    ++this.optionsRequest;
    clearTimeout(this.timer);
  }
  async loadEstates(): Promise<void> {
    const ticket = ++this.optionsRequest;
    this.optionsLoading.set(true);
    this.optionsError.set('');
    try {
      const estates = await this.billing.estateOptions();
      if (ticket === this.optionsRequest) this.estates.set(estates);
    } catch (error) {
      if (ticket === this.optionsRequest)
        this.optionsError.set(this.message(error, 'Estates could not be loaded.'));
    } finally {
      if (ticket === this.optionsRequest) this.optionsLoading.set(false);
    }
  }
  private query(): DebtFilters {
    const f = this.filters.getRawValue();
    return {
      year: f.year,
      estateId: f.estateId,
      search: f.search.trim(),
      balance: f.balance,
      period: f.period ? Number(f.period) : null,
      sort: this.sort,
      descending: this.descending,
      groupByEstate: this.grouped(),
    };
  }
  filtersMatch(): boolean {
    return this.filters.valid && !!this.page() && this.loadedKey === JSON.stringify(this.query());
  }
  pickEstate(id: number | null): void {
    this.filters.controls.estateId.setValue(id);
    void this.reload();
  }
  groupEstate(value: boolean): void {
    this.grouped.set(value);
    void this.reload();
  }
  searchChanged(): void {
    clearTimeout(this.timer);
    this.timer = setTimeout(() => void this.reload(), 300);
  }
  reload(): Promise<void> {
    clearTimeout(this.timer);
    return this.fetch(0);
  }
  more(): void {
    if (!this.loading() && !this.working() && this.filtersMatch())
      void this.fetch(this.items().length);
  }
  sorted(args: SortEventArgs): void {
    if (args.requestType !== 'sorting') return;
    const sort = args.columnName || '',
      descending = args.direction === 'Descending';
    if (sort === this.sort && descending === this.descending) return;
    this.sort = sort;
    this.descending = descending;
    void this.reload();
  }
  private async fetch(skip: number): Promise<void> {
    if (this.working()) return;
    const ticket = ++this.request;
    if (skip === 0) {
      this.page.set(null);
      this.items.set([]);
      this.loadedKey = '';
    }
    this.error.set('');
    if (this.filters.invalid) {
      this.loading.set(false);
      this.error.set('Choose a valid year, estate, search and payment period.');
      return;
    }
    const f = this.query();
    this.loading.set(true);
    try {
      const page = await this.reports.get(f, skip);
      if (ticket !== this.request) return;
      const previous = this.page();
      if (
        skip > 0 &&
        previous &&
        (page.total !== previous.total ||
          page.totalBalance !== previous.totalBalance ||
          page.totalPaid !== previous.totalPaid ||
          page.totalBf !== previous.totalBf)
      ) {
        this.error.set('Billing balances changed while loading. Refresh the report.');
        return;
      }
      this.page.set(page);
      this.loadedKey = JSON.stringify(f);
      this.items.set(
        skip === 0
          ? page.items
          : [
              ...this.items(),
              ...page.items.filter((row) => !this.items().some((old) => old.rowId === row.rowId)),
            ],
      );
    } catch (error) {
      if (ticket === this.request)
        this.error.set(this.message(error, 'Balances could not be loaded.'));
    } finally {
      if (ticket === this.request) this.loading.set(false);
    }
  }
  doubleClick(args: RecordDoubleClickEventArgs): void {
    const row = args.rowData as DebtRow | undefined;
    if (row?.rowId) this.show(row);
  }
  show(row: DebtRow): void {
    this.shownYear.set(this.page()?.year ?? this.filters.controls.year.value);
    this.shownAccount.set(row.account);
  }
  async output(kind: 'print' | 'excel'): Promise<void> {
    if (this.working() || this.loading() || !this.page()?.total || !this.filtersMatch()) return;
    const f = this.query(),
      ticket = ++this.workRequest;
    this.working.set(kind);
    this.error.set('');
    try {
      const [header, page] = await Promise.all([
        this.billing.printHeader(),
        this.reports.get(f, 0, true),
      ]);
      completeDebt(page);
      if (kind === 'print') {
        const pdf = await this.renderer.renderTableReport(debtReport(header, page));
        if (ticket === this.workRequest) this.pdf.set(pdf);
      } else {
        const file = await this.excel.render(
          debtWorkbook(page, header),
          `who-owes-${page.year}-${page.estateName || 'all-estates'}`,
        );
        if (ticket === this.workRequest && this.filtersMatch()) this.excel.download(file);
      }
    } catch (error) {
      if (ticket === this.workRequest)
        this.error.set(
          this.message(
            error,
            error instanceof Error ? error.message : 'The report could not be produced.',
          ),
        );
    } finally {
      if (ticket === this.workRequest) this.working.set('');
    }
  }
  private message(error: unknown, fallback: string): string {
    return error instanceof ApiError ? error.detail || error.message : fallback;
  }
}
