import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked, viewChild } from '@angular/core';
import { FormArray, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { IconComponent } from '../../shared/icon.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { AccountsService, isoDate, Service } from '../accounts/accounts.service';
import { CreditCustomerPickerComponent } from './credit-customer-picker.component';
import { invoicePdf } from './invoice-pdf';
import { ServicePickerComponent } from './service-picker.component';
import { addDays, CreditCustomer, DEFAULT_DUE_DAYS, Invoice, INVOICE_STATUS_CLASS, InvoiceInput, InvoicesService } from './invoices.service';

type LineForm = FormGroup<{ serviceId: FormControl<number | null>; description: FormControl<string>; quantity: FormControl<number | null>; unitPrice: FormControl<number | null> }>;
const MAX_LINES = 100;

/**
 * M12 invoice: New (credit customers only, lines from the services price list or typed, due date the invoice date + 30 days)
 * and View (lines, payments, Print / Download PDF, Cancel with a reason while nothing is paid). Invoices are never edited.
 */
@Component({
  selector: 'app-invoice-dialog', imports: [ReactiveFormsModule, DialogComponent, PdfPreviewDialogComponent, IconComponent, CreditCustomerPickerComponent, ServicePickerComponent, DecimalPipe, DatePipe],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [extraWide]="true" (dismissed)="cancel()" [title]="invoice() ? 'Invoice ' + invoice()!.number : 'New invoice'"
      [description]="invoice() ? invoice()!.customerName + ' · ' + invoice()!.customerAccount : 'Only credit customers can be invoiced.'">
      @if (invoice(); as i) {
        <div class="grid gap-3">
          <dl class="grid grid-cols-2 gap-2 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm sm:grid-cols-4">
            <div><dt class="text-xs text-slate-500">Date</dt><dd class="font-semibold">{{ i.date | date: 'dd MMM yyyy' }}</dd></div>
            <div><dt class="text-xs text-slate-500">Due date</dt><dd class="font-semibold">{{ i.dueDate | date: 'dd MMM yyyy' }}</dd></div>
            <div><dt class="text-xs text-slate-500">Status</dt><dd><span class="rounded px-1.5 py-0.5 text-xs font-semibold" [class]="statusClass[i.status]">{{ i.status }}</span></dd></div>
            <div><dt class="text-xs text-slate-500">Created by</dt><dd>{{ i.username }}</dd></div>
          </dl>
          <div class="overflow-auto rounded-md border border-slate-300">
            <table class="w-full min-w-[560px] border-collapse text-sm">
              <thead class="bg-slate-100 text-left text-xs font-semibold text-slate-600">
                <tr><th scope="col" class="px-3 py-2">Description</th><th scope="col" class="w-20 px-3 py-2 text-right">Qty</th>
                  <th scope="col" class="w-32 px-3 py-2 text-right">Unit price</th><th scope="col" class="w-32 px-3 py-2 text-right">Amount</th></tr>
              </thead>
              <tbody>
                @for (l of i.lines; track l.id) {
                  <tr class="border-t border-slate-100"><td class="px-3 py-2">{{ l.description }}</td><td class="px-3 py-2 text-right tabular-nums">{{ l.quantity }}</td>
                    <td class="px-3 py-2 text-right tabular-nums">{{ l.unitPrice | number: '1.2-2' }}</td><td class="px-3 py-2 text-right tabular-nums">{{ l.total | number: '1.2-2' }}</td></tr>
                }
              </tbody>
              <tfoot class="text-sm">
                <tr class="border-t border-slate-300"><td colspan="3" class="px-3 py-1 text-right text-slate-600">Total</td><td class="px-3 py-1 text-right font-semibold tabular-nums">{{ i.total | number: '1.2-2' }}</td></tr>
                <tr><td colspan="3" class="px-3 py-1 text-right text-slate-600">Paid</td><td class="px-3 py-1 text-right tabular-nums">{{ i.paid | number: '1.2-2' }}</td></tr>
                <tr><td colspan="3" class="px-3 py-1 text-right text-slate-600">Balance due</td>
                  <td class="px-3 py-1 text-right font-semibold tabular-nums" [class.text-red-700]="i.status !== 'Cancelled' && i.balance > 0">{{ (i.status === 'Cancelled' ? 0 : i.balance) | number: '1.2-2' }}</td></tr>
              </tfoot>
            </table>
          </div>
          @if (i.notes) { <p class="text-sm"><span class="text-slate-500">Notes:</span> {{ i.notes }}</p> }
          @if (i.cancelReason) { <p class="rounded-md border border-slate-200 bg-slate-50 px-3 py-2 text-sm" role="note">Cancelled: {{ i.cancelReason }}</p> }
          @if (i.payments.length) {
            <section class="rounded-md border border-slate-200 bg-slate-50 p-3 text-sm" aria-label="Payments received">
              <p class="text-xs font-semibold text-slate-600">Payments received</p>
              <ul class="mt-1 grid gap-0.5">
                @for (p of i.payments; track p.receiptId) {
                  <li class="tabular-nums" [class.line-through]="p.reversed" [class.text-slate-400]="p.reversed">
                    {{ p.receiptNumber }} · {{ p.date | date: 'dd MMM yyyy' }} · {{ p.amount | number: '1.2-2' }} · {{ p.mode }}@if (p.reversed) { · reversed}</li>
                }
              </ul>
            </section>
          }
          @if (cancelling()) {
            <form id="invoice-cancel-form" class="grid gap-2 rounded-md border border-red-200 bg-red-50 p-3" (ngSubmit)="confirmCancel()" novalidate>
              <label class="text-sm">Why is this invoice being cancelled?<span class="text-red-600" aria-hidden="true"> *</span>
                <input class="mt-1" [formControl]="reason" maxlength="150" autocomplete="off" data-dialog-initial-focus />
              </label>
              <div class="flex gap-2">
                <button type="submit" class="confirm-button" [disabled]="busy()">{{ busy() ? 'Cancelling…' : 'Cancel invoice' }}</button>
                <button type="button" class="secondary" [disabled]="busy()" (click)="cancelling.set(false)">Keep invoice</button>
              </div>
            </form>
          }
        </div>
      } @else {
        <form id="invoice-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3" novalidate>
          <div class="grid gap-3 sm:grid-cols-[minmax(0,2fr)_minmax(0,1fr)_minmax(0,1fr)]">
            <div>
              <span class="block text-sm font-medium">Customer<span class="text-red-600" aria-hidden="true"> *</span></span>
              <app-credit-customer-picker class="mt-1" [value]="customer()" [invalid]="submitted() && !customer()" [autofocus]="true" (picked)="chooseCustomer($event)" />
            </div>
            <label>Invoice date<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" type="date" formControlName="date" [max]="today" [attr.aria-invalid]="invalid('date')" />
            </label>
            <label>Due date<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" type="date" formControlName="dueDate" [min]="form.controls.date.value" [attr.aria-invalid]="invalid('dueDate')" (input)="dueEdited = true" />
            </label>
          </div>

          <section class="flex min-h-[340px] flex-col rounded-md border border-slate-300" aria-label="Invoice items">
            <div class="border-b border-slate-300 bg-slate-50" [formGroup]="entry">
              <table class="w-full min-w-[760px] border-collapse text-sm">
                <thead class="bg-slate-100 text-left text-xs font-semibold text-slate-600">
                  <tr><th scope="col" class="px-3 py-2">Item</th><th scope="col" class="w-28 px-3 py-2">Quantity</th><th scope="col" class="w-36 px-3 py-2">Price</th>
                    <th scope="col" class="w-36 px-3 py-2">Total</th><th scope="col" class="w-24 px-3 py-2 text-right">Action</th></tr>
                </thead>
                <tbody>
                  <tr class="align-top">
                    <td class="px-3 py-2">
                      <app-service-picker #itemPicker [services]="services()" [text]="entryText()" [invalid]="!!entryError() && !entryText().trim()"
                        (textChange)="setEntryText($event)" (picked)="servicePicked($event)" (commit)="confirmEntry()" />
                    </td>
                    <td class="px-3 py-2"><input type="number" inputmode="decimal" step="0.01" min="0.01" formControlName="quantity" aria-label="Entry quantity"
                      (keydown.enter)="$event.preventDefault(); confirmEntry()" /></td>
                    <td class="px-3 py-2"><input type="number" inputmode="decimal" step="0.01" min="0" formControlName="unitPrice" aria-label="Entry price"
                      (keydown.enter)="$event.preventDefault(); confirmEntry()" /></td>
                    <td class="px-3 py-2"><input class="bg-slate-100 tabular-nums" type="text" readonly tabindex="-1" aria-label="Entry total" [value]="entryTotal() | number: '1.2-2'" /></td>
                    <td class="px-3 py-2 text-right whitespace-nowrap">
                      <button type="button" class="inline-flex size-9 items-center justify-center rounded-md border border-emerald-300 text-emerald-700 hover:bg-emerald-50 disabled:opacity-40"
                        [disabled]="form.controls.lines.length >= maxLines" (click)="confirmEntry()" title="Add item to the list" aria-label="Add item to the list">
                        <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="20 6 9 17 4 12" /></svg>
                      </button>
                      <button type="button" class="ml-1 inline-flex size-9 items-center justify-center rounded-md border border-slate-300 text-slate-500 hover:bg-slate-100"
                        (click)="resetEntry()" title="Clear the entry row" aria-label="Clear the entry row">
                        <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6 6 18" /></svg>
                      </button>
                    </td>
                  </tr>
                </tbody>
              </table>
              @if (entryError()) { <p class="field-error px-3 pb-2" role="alert">{{ entryError() }}</p> }
            </div>

            <div class="min-h-0 flex-1 overflow-auto">
              <table class="w-full min-w-[760px] border-collapse text-sm">
                <thead class="sticky top-0 bg-slate-100 text-left text-xs font-semibold text-slate-600">
                  <tr><th scope="col" class="w-12 px-3 py-2">#</th><th scope="col" class="px-3 py-2">Description</th><th scope="col" class="w-28 px-3 py-2 text-right">Quantity</th>
                    <th scope="col" class="w-36 px-3 py-2 text-right">Price</th><th scope="col" class="w-36 px-3 py-2 text-right">Total</th><th scope="col" class="w-24 px-3 py-2 text-right">Action</th></tr>
                </thead>
                <tbody formArrayName="lines">
                  @for (line of form.controls.lines.controls; track line; let n = $index) {
                    <tr class="border-t border-slate-100 align-middle" [formGroupName]="n">
                      <td class="px-3 py-1.5 tabular-nums text-slate-500">{{ n + 1 }}</td>
                      <td class="px-3 py-1.5">{{ line.controls.description.value }}
                        @if (line.controls.serviceId.value !== null) { <span class="ml-1 rounded bg-blue-50 px-1.5 py-0.5 text-xs text-blue-800">service</span> }</td>
                      <td class="px-3 py-1.5"><input type="number" inputmode="decimal" step="0.01" min="0.01" formControlName="quantity" (keydown.enter)="$event.preventDefault()"
                        [attr.aria-label]="'Quantity, line ' + (n + 1)" [attr.aria-invalid]="lineInvalid(line, 'quantity')" /></td>
                      <td class="px-3 py-1.5"><input type="number" inputmode="decimal" step="0.01" min="0" formControlName="unitPrice" (keydown.enter)="$event.preventDefault()"
                        [attr.aria-label]="'Price, line ' + (n + 1)" [attr.aria-invalid]="lineInvalid(line, 'unitPrice')" /></td>
                      <td class="px-3 py-1.5 text-right font-medium tabular-nums">{{ lineTotal(line) | number: '1.2-2' }}</td>
                      <td class="px-3 py-1.5 text-right">
                        <button type="button" class="row-action" (click)="removeLine(n)" title="Remove line" [attr.aria-label]="'Remove line ' + (n + 1)">
                          <app-icon name="delete" class="h-4 w-4" /></button>
                      </td>
                    </tr>
                  } @empty {
                    <tr><td colspan="6" class="px-3 py-10 text-center text-slate-500">
                      <svg viewBox="0 0 24 24" class="mx-auto mb-2 h-10 w-10 text-slate-400" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                        <path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8Z" /><path d="M14 3v5h5M9 13h6M9 17h6" /></svg>
                      <p class="font-semibold text-slate-700">No entries</p><p class="text-xs">Add items to get started</p>
                    </td></tr>
                  }
                </tbody>
              </table>
            </div>

            <div class="flex flex-wrap items-center justify-between gap-3 border-t border-slate-300 bg-slate-50 px-3 py-2 text-sm">
              <span class="text-slate-600">Entries <strong class="tabular-nums text-blue-800">{{ form.controls.lines.length }}</strong>
                <span class="ml-3">Items <strong class="tabular-nums text-blue-800">{{ itemCount() | number: '1.0-2' }}</strong></span></span>
              <span class="text-slate-600">Net Amount <strong class="text-base tabular-nums text-blue-800">{{ total() | number: '1.2-2' }}</strong></span>
            </div>
          </section>

          <label>Notes<span class="font-normal text-slate-500"> (optional, printed on the invoice)</span>
            <textarea class="mt-1" rows="2" formControlName="notes" maxlength="255"></textarea>
          </label>
          @if (submitted() && problem()) { <p class="field-error" role="alert">{{ problem() }}</p> }
        </form>
      }
      @if (error()) { <p role="alert" class="error-notice mt-3">{{ error() }}</p> }
      <div dialog-actions>
        @if (invoice(); as i) {
          <button type="button" class="primary" [disabled]="busy() || printing()" (click)="print()">{{ printing() ? 'Preparing…' : 'Print / Download' }}</button>
          @if (canWrite() && i.status !== 'Cancelled' && i.paid === 0 && !cancelling()) {
            <button type="button" class="secondary" [disabled]="busy()" (click)="startCancel()">Cancel invoice</button>
          }
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="closed.emit()">Close</button>
        } @else {
          <button type="submit" form="invoice-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save invoice' }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
        }
      </div>
    </app-dialog>
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Invoice ' + (invoice()?.number ?? '')" (closed)="pdf.set(null)" />`
})
export class InvoiceDialogComponent {
  private readonly invoices = inject(InvoicesService);
  private readonly accounts = inject(AccountsService);
  private readonly auth = inject(AuthService);
  private readonly dialogs = inject(DialogService);
  private readonly renderer = inject(PdfRendererService);
  private readonly itemPicker = viewChild<ServicePickerComponent>('itemPicker');
  readonly open = input(false);
  /** null opens a new invoice. */
  readonly invoiceId = input<number | null>(null);
  readonly canWrite = input(false);
  readonly saved = output<Invoice>();
  readonly closed = output<void>();
  readonly statusClass = INVOICE_STATUS_CLASS;
  readonly today = isoDate();
  readonly maxLines = MAX_LINES;
  readonly invoice = signal<Invoice | null>(null);
  readonly busy = signal(false);
  readonly printing = signal(false);
  readonly error = signal('');
  readonly submitted = signal(false);
  readonly cancelling = signal(false);
  readonly pdf = signal<RenderedPdf | null>(null);
  readonly reason = new FormControl('', { nonNullable: true });
  readonly customer = signal<CreditCustomer | null>(null);
  readonly services = signal<Service[]>([]);
  /** Entry row: the item text and the service it came from (cleared when the text no longer matches that service). */
  readonly entryText = signal('');
  readonly entryServiceId = signal<number | null>(null);
  readonly entryError = signal('');
  readonly entry = new FormGroup({
    quantity: new FormControl<number | null>(1),
    unitPrice: new FormControl<number | null>(null)
  });
  /** Recomputed from the forms on every change so the totals follow typing. */
  private readonly formTick = signal(0);
  readonly total = computed(() => { this.formTick(); return this.form.controls.lines.controls.reduce((sum, l) => sum + this.lineTotal(l), 0); });
  readonly itemCount = computed(() => { this.formTick(); return this.form.controls.lines.controls.reduce((sum, l) => sum + (Number(l.controls.quantity.value ?? 0) || 0), 0); });
  readonly entryTotal = computed(() => {
    this.formTick();
    const q = Number(this.entry.controls.quantity.value ?? 0) || 0, p = Number(this.entry.controls.unitPrice.value ?? 0) || 0;
    return Math.round(q * p * 100) / 100;
  });
  dueEdited = false;
  readonly form = new FormGroup({
    date: new FormControl(isoDate(), { nonNullable: true, validators: [Validators.required] }),
    dueDate: new FormControl(addDays(isoDate(), DEFAULT_DUE_DAYS), { nonNullable: true, validators: [Validators.required] }),
    notes: new FormControl('', { nonNullable: true }),
    lines: new FormArray<LineForm>([])
  });

  constructor() {
    effect(() => { if (this.open()) { const id = this.invoiceId(); untracked(() => void this.load(id)); } });
    this.form.valueChanges.subscribe(() => this.formTick.update(n => n + 1));
    this.entry.valueChanges.subscribe(() => this.formTick.update(n => n + 1));
    this.form.controls.date.valueChanges.subscribe(date => {
      if (!this.dueEdited && date) this.form.controls.dueDate.setValue(addDays(date, DEFAULT_DUE_DAYS), { emitEvent: false });
    });
  }

  invalid(name: 'date' | 'dueDate'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }
  lineInvalid(line: LineForm, name: 'quantity' | 'unitPrice'): boolean { const c = line.controls[name]; return c.invalid && (c.touched || this.submitted()); }
  lineTotal(line: LineForm): number {
    const q = Number(line.controls.quantity.value ?? 0) || 0, p = Number(line.controls.unitPrice.value ?? 0) || 0;
    return Math.round(q * p * 100) / 100;
  }

  problem(): string {
    if (!this.customer()) return 'Choose the credit customer to invoice.';
    const c = this.form.controls;
    if (c.date.invalid) return 'Enter the invoice date.';
    if (c.dueDate.invalid || (c.dueDate.value && c.dueDate.value < c.date.value)) return 'The due date cannot be before the invoice date.';
    if (this.entryText().trim()) return 'The entry row has an item that is not in the list yet: press ✓ (or Enter) to add it, or clear it.';
    if (c.lines.length === 0) return 'Add at least one item to the invoice.';
    for (const [n, line] of c.lines.controls.entries()) {
      if (line.controls.quantity.invalid) return `Line ${n + 1}: quantity must be more than zero.`;
      if (line.controls.unitPrice.invalid) return `Line ${n + 1}: price must be zero or more.`;
    }
    if (this.total() <= 0) return 'The invoice total must be more than zero.';
    return '';
  }

  private async load(id: number | null): Promise<void> {
    this.error.set(''); this.submitted.set(false); this.cancelling.set(false); this.reason.reset(''); this.pdf.set(null);
    if (id !== null) {
      this.invoice.set(null); this.busy.set(true);
      try { this.invoice.set(await this.invoices.invoice(id)); }
      catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The invoice could not be loaded.'); }
      finally { this.busy.set(false); }
      return;
    }
    this.invoice.set(null); this.customer.set(null); this.dueEdited = false;
    this.form.controls.lines.clear({ emitEvent: false });
    this.form.reset({ date: isoDate(), dueDate: addDays(isoDate(), DEFAULT_DUE_DAYS), notes: '' });
    this.resetEntry(false);
    if (this.services().length === 0 && this.auth.can('services.read')) {
      try { this.services.set(await this.accounts.services()); } catch { /* the description is typed instead */ }
    }
  }

  chooseCustomer(c: CreditCustomer | null): void { this.customer.set(c); this.form.markAsDirty(); }

  setEntryText(text: string): void {
    this.entryText.set(text); this.entryError.set('');
    const s = this.services().find(x => x.id === this.entryServiceId());
    if (s && s.name !== text) this.entryServiceId.set(null);
  }
  servicePicked(s: Service): void {
    this.entryText.set(s.name); this.entryServiceId.set(s.id); this.entryError.set('');
    this.entry.patchValue({ unitPrice: s.charges, quantity: this.entry.controls.quantity.value || 1 });
  }
  resetEntry(focus = true): void {
    this.entryText.set(''); this.entryServiceId.set(null); this.entryError.set('');
    this.entry.reset({ quantity: 1, unitPrice: null });
    if (focus) this.itemPicker()?.focus();
  }

  /** Adds the entry row to the list; the same service at the same price adds to that line's quantity. */
  confirmEntry(): void {
    const description = this.entryText().trim();
    const quantity = Number(this.entry.controls.quantity.value), unitPrice = Number(this.entry.controls.unitPrice.value);
    const twoDp = (v: number) => Math.round(v * 100) / 100 === v;
    if (!description) { this.entryError.set('Choose a service or type a description.'); this.itemPicker()?.focus(); return; }
    if (description.length > 255) { this.entryError.set('The description can be at most 255 characters.'); return; }
    if (this.entry.controls.quantity.value === null || !(quantity > 0) || !twoDp(quantity)) { this.entryError.set('Quantity must be more than zero, at most two decimal places.'); return; }
    if (this.entry.controls.unitPrice.value === null || !(unitPrice >= 0) || !twoDp(unitPrice)) { this.entryError.set('Enter the price: zero or more, at most two decimal places.'); return; }
    const lines = this.form.controls.lines, serviceId = this.entryServiceId();
    const same = serviceId === null ? undefined
      : lines.controls.find(l => l.controls.serviceId.value === serviceId && Number(l.controls.unitPrice.value) === unitPrice && l.controls.description.value === description);
    if (same) same.controls.quantity.setValue(Math.round((Number(same.controls.quantity.value) + quantity) * 100) / 100);
    else {
      if (lines.length >= MAX_LINES) { this.entryError.set(`An invoice can have at most ${MAX_LINES} lines.`); return; }
      lines.push(new FormGroup({
        serviceId: new FormControl<number | null>(serviceId),
        description: new FormControl(description, { nonNullable: true, validators: [Validators.required, Validators.pattern(/\S/)] }),
        quantity: new FormControl<number | null>(quantity, [Validators.required, Validators.min(0.01)]),
        unitPrice: new FormControl<number | null>(unitPrice, [Validators.required, Validators.min(0)])
      }));
    }
    this.form.markAsDirty();
    this.resetEntry();
  }
  removeLine(n: number): void { this.form.controls.lines.removeAt(n); this.form.markAsDirty(); }

  async save(): Promise<void> {
    if (this.busy() || this.invoice()) return;
    this.submitted.set(true); this.error.set('');
    const customer = this.customer();
    if (this.form.invalid || !customer || this.problem()) { this.form.markAllAsTouched(); return; }
    const v = this.form.getRawValue();
    if (v.lines.some(l => Math.round(l.quantity! * 100) / 100 !== l.quantity || Math.round(l.unitPrice! * 100) / 100 !== l.unitPrice)) {
      this.error.set('Quantities and prices: at most two decimal places.'); return;
    }
    const input: InvoiceInput = {
      customerId: customer.id, date: v.date, dueDate: v.dueDate || null, notes: v.notes.trim() || null,
      lines: v.lines.map(l => ({ serviceId: l.serviceId, description: l.description.trim(), quantity: l.quantity!, unitPrice: l.unitPrice! }))
    };
    this.busy.set(true);
    try {
      const created = await this.invoices.create(input);
      this.form.markAsPristine();
      this.invoice.set(created); this.submitted.set(false);
      this.saved.emit(created);
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.detail || failure?.message || 'The invoice could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  startCancel(): void { this.reason.reset(''); this.error.set(''); this.cancelling.set(true); }
  async confirmCancel(): Promise<void> {
    const i = this.invoice(); if (!i || this.busy()) return;
    const reason = this.reason.value.trim();
    if (!reason) { this.error.set('Enter why the invoice is being cancelled.'); return; }
    this.busy.set(true); this.error.set('');
    try {
      const cancelled = await this.invoices.cancel(i.id, i.version, reason);
      this.invoice.set(cancelled); this.cancelling.set(false); this.saved.emit(cancelled);
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 409 ? 'This invoice changed since you opened it. Close and open it again.'
        : failure?.detail || failure?.message || 'The invoice could not be cancelled.');
    } finally { this.busy.set(false); }
  }

  async print(): Promise<void> {
    const i = this.invoice(); if (!i || this.printing()) return;
    this.printing.set(true); this.error.set('');
    try { this.pdf.set(await this.renderer.renderDocument(invoicePdf(await this.invoices.invoicePrint(i.id)))); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The invoice PDF could not be created.'); }
    finally { this.printing.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (!this.invoice() && this.form.dirty && !await this.dialogs.confirm('Discard invoice?', 'The invoice has not been saved.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
