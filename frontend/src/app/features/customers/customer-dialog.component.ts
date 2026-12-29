import { DecimalPipe } from '@angular/common';
import {
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
} from '@angular/core';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { ApiError, Customer, CustomerInput, Estate } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { CustomersService } from './customers.service';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { AutomationService } from '../automation/automation.service';
import { PHONE_FORMAT, phoneKey } from './phone';

export const MONTHS = [
  'January',
  'February',
  'March',
  'April',
  'May',
  'June',
  'July',
  'August',
  'September',
  'October',
  'November',
  'December',
];
export const PERIODS = [
  { value: 1, label: 'Monthly' },
  { value: 3, label: 'Quarterly' },
  { value: 6, label: 'Half yearly' },
  { value: 12, label: 'Yearly' },
];
/** M33: garbage pickup days, in week order (no Sunday). */
export const PICKUP_DAYS = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

const STATUSES = ['Active', 'InActive'];
const CATEGORIES = ['Cash', 'Credit'];
const twoDecimals = (control: AbstractControl): ValidationErrors | null =>
  control.value === null || Math.round(control.value * 100) / 100 === control.value
    ? null
    : { decimals: true };
const day = (value: string | null | undefined) => (value ? value.slice(0, 10) : '');
/** Today on this device, so the dates are never blank; the server date replaces it as soon as the defaults load. */
const localDay = () => {
  const d = new Date();
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};

/** Port of desktop Frm/Client/Customer: Save (close), Save More (clear for another), Close (no save). */
@Component({
  selector: 'app-customer-dialog',
  imports: [ReactiveFormsModule, DialogComponent, DecimalPipe, EstatePickerComponent],
  template: ` <app-dialog
    [open]="open()"
    [wide]="true"
    [busy]="busy()"
    (dismissed)="cancel()"
    [title]="!canWrite() ? 'Customer details' : customerId() ? 'Edit customer' : 'New customer'"
    [description]="
      customerId()
        ? 'Account ' + account() + ' · House code ' + (houseCodeNote() || '-')
        : 'Account ' + (account() || '…') + ' (assigned on save) · ' + houseCodeNote()
    "
  >
    <form
      id="customer-form"
      [formGroup]="form"
      (ngSubmit)="save(false)"
      class="grid gap-3 sm:grid-cols-3"
      novalidate
    >
      <label class="sm:col-span-2"
        >Full name<span class="text-red-600" aria-hidden="true"> *</span>
        <input
          class="mt-1 uppercase"
          formControlName="name"
          maxlength="100"
          autocomplete="off"
          data-dialog-initial-focus
          [attr.aria-invalid]="invalid('name')"
        />
      </label>
      <label
        >Status
        <select class="mt-1" formControlName="status" [attr.aria-invalid]="invalid('status')">
          @for (s of statusOptions(); track s) {
            <option [value]="s">{{ s }}</option>
          }
        </select>
      </label>
      <label class="sm:col-span-2"
        >M-Pesa name<span class="text-red-600" aria-hidden="true"> *</span>
        <span class="mt-1 flex gap-2"
          ><input
            formControlName="mpesaName"
            maxlength="255"
            autocomplete="off"
            [attr.aria-invalid]="invalid('mpesaName')"
          />
          @if (canWrite()) {
            <button
              type="button"
              class="secondary shrink-0 !px-2 !py-1 text-xs"
              [disabled]="busy()"
              (click)="copyName()"
            >
              Same as name
            </button>
          }
        </span>
      </label>
      <label
        >Category
        <select class="mt-1" formControlName="category" [attr.aria-invalid]="invalid('category')">
          @for (c of categoryOptions(); track c) {
            <option [value]="c">{{ c }}</option>
          }
        </select>
      </label>
      <label
        >Tel number<span class="text-red-600" aria-hidden="true"> *</span
        ><input
          class="mt-1"
          formControlName="contact1"
          required
          aria-required="true"
          maxlength="16"
          inputmode="tel"
          autocomplete="off"
          (blur)="checkPhone('contact1')"
          [attr.aria-invalid]="invalid('contact1') || !!phoneNote().contact1"
          aria-describedby="customer-tel1-note"
        />
        <span
          id="customer-tel1-note"
          class="field-error"
          [class.hidden]="!phoneNote().contact1 && !formatError('contact1')"
          role="status"
          >{{ phoneNote().contact1 || phoneFormat }}</span
        >
        @if (sharedNote().contact1) {
          <span class="mt-1 block text-xs text-amber-800" role="status">{{
            sharedNote().contact1
          }}</span>
        }
      </label>
      <label
        >Second tel<input
          class="mt-1"
          formControlName="contact2"
          maxlength="16"
          inputmode="tel"
          autocomplete="off"
          (blur)="checkPhone('contact2')"
          [attr.aria-invalid]="invalid('contact2') || !!phoneNote().contact2"
          aria-describedby="customer-tel2-note"
        />
        <span
          id="customer-tel2-note"
          class="field-error"
          [class.hidden]="
            !phoneNote().contact2 &&
            !form.controls.contact2.hasError('same') &&
            !formatError('contact2')
          "
          role="status"
        >
          {{
            phoneNote().contact2 ||
              (formatError('contact2') ? phoneFormat : 'Must differ from the tel number.')
          }}</span
        >
        @if (sharedNote().contact2) {
          <span class="mt-1 block text-xs text-amber-800" role="status">{{
            sharedNote().contact2
          }}</span>
        }
      </label>
      <label
        >Account date<span class="text-red-600" aria-hidden="true"> *</span
        ><input
          class="mt-1"
          type="date"
          formControlName="accountDate"
          [attr.aria-invalid]="invalid('accountDate')"
          [attr.min]="customerId() === null ? dateBounds()?.min : null"
          [attr.max]="customerId() === null ? dateBounds()?.max : null"
          aria-describedby="customer-date-note"
        />
        <span
          id="customer-date-note"
          class="field-error"
          [class.hidden]="
            !form.controls.accountDate.hasError('earlyDate') &&
            !form.controls.accountDate.hasError('futureDate')
          "
        >
          {{
            form.controls.accountDate.hasError('futureDate')
              ? 'Cannot be in the future.'
              : 'Must be in ' + (dateBounds()?.min ?? '').slice(0, 4) + '.'
          }}</span
        >
      </label>
      <label
        >ID number<input
          class="mt-1 uppercase"
          formControlName="idNo"
          maxlength="30"
          autocomplete="off"
          [attr.aria-invalid]="invalid('idNo')"
          aria-describedby="customer-id-note"
        />
        <span id="customer-id-note" class="field-error" [class.hidden]="!invalid('idNo')"
          >Up to 30 letters, digits, / or -.</span
        >
      </label>
      <div>
        <span class="block text-sm font-medium">System account no.</span>
        <span class="mt-1 flex gap-2">
          <input
            [value]="systemAccountNo() || (customerId() ? 'Not assigned' : 'Assigned on save')"
            readonly
            aria-label="System account number"
          />
          @if (customerId() && systemAccountNo() && canSend()) {
            <button
              type="button"
              class="secondary shrink-0 !px-2 !py-1 text-xs"
              [disabled]="busy()"
              (click)="sendAccountNumber()"
              title="SMS this customer their system account number (ACCOUNT NUMBER template)"
            >
              Send by SMS
            </button>
          }
        </span>
      </div>
      <div>
        <span class="block text-sm font-medium"
          >Estate<span class="text-red-600" aria-hidden="true"> *</span></span
        >
        <app-estate-picker
          class="mt-1"
          [estates]="estates()"
          [value]="selectedEstate()"
          [loading]="estatesLoading()"
          placeholder="Select an estate"
          [invalid]="invalid('estateId')"
          [disabled]="form.controls.estateId.disabled"
          (picked)="pickEstate($event)"
        />
      </div>
      <label
        >House no.<input
          class="mt-1 uppercase"
          formControlName="houseNo"
          maxlength="45"
          autocomplete="off"
          [attr.aria-invalid]="invalid('houseNo')"
      /></label>
      <label
        >Road<input
          class="mt-1"
          formControlName="road"
          maxlength="150"
          autocomplete="off"
          [attr.aria-invalid]="invalid('road')"
      /></label>
      <label
        >Payment period<span class="text-red-600" aria-hidden="true"> *</span>
        <select
          class="mt-1"
          formControlName="paymentPeriod"
          [attr.aria-invalid]="invalid('paymentPeriod')"
        >
          <option [ngValue]="null" disabled>Select</option>
          @for (p of periods; track p.value) {
            <option [ngValue]="p.value">{{ p.label }}</option>
          }
        </select>
      </label>
      <label
        >Charges<span class="text-red-600" aria-hidden="true"> *</span
        ><input
          class="mt-1"
          type="number"
          inputmode="decimal"
          step="0.01"
          min="0.01"
          formControlName="charges"
          [attr.aria-invalid]="invalid('charges')"
      /></label>
      <div>
        <label for="customer-fp-month"
          >First payment month<span class="text-red-600" aria-hidden="true"> *</span></label
        >
        <div class="mt-1 flex gap-2">
          <select
            id="customer-fp-month"
            class="min-w-0 flex-1"
            formControlName="firstPaymentMonth"
            [attr.aria-invalid]="invalid('firstPaymentMonth')"
          >
            @for (m of months; track m) {
              <option [value]="m">{{ m }}</option>
            }
          </select>
          @if (!customerId()) {
            <select
              class="w-24 shrink-0"
              formControlName="firstPaymentYear"
              aria-label="First payment year"
              aria-describedby="customer-fp-note"
            >
              @for (y of yearOptions(); track y) {
                <option [ngValue]="y">{{ y }}</option>
              }
            </select>
          }
        </div>
        @if (!customerId() && billingStarts()) {
          <span id="customer-fp-note" class="mt-1 block text-xs text-slate-600"
            >Billing starts {{ billingStarts() }}</span
          >
        }
      </div>
      <label
        >Last pay date<input class="mt-1" type="date" formControlName="previousPayDate"
      /></label>
      <label
        >Pickup day
        <select class="mt-1" formControlName="pickupDay">
          <option value="">Not set</option>
          @for (d of pickupDays; track d) {
            <option [value]="d">{{ d }}</option>
          }
        </select>
      </label>
      @if (customerId()) {
        <label
          >Opening balance<input
            class="mt-1 text-right"
            [value]="currentBalance() | number: '1.2-2'"
            readonly
            aria-describedby="customer-balance-help"
        /></label>
      } @else {
        <label
          >Opening balance<input
            class="mt-1"
            type="number"
            inputmode="decimal"
            step="0.01"
            formControlName="openingBalance"
            aria-describedby="customer-balance-help"
            [attr.aria-invalid]="invalid('openingBalance')"
        /></label>
      }
      <div class="flex flex-wrap items-end gap-x-5 gap-y-2 pb-2">
        <label class="flex items-center gap-2 font-normal"
          ><input type="checkbox" class="!w-auto" formControlName="smsAllowed" />SMS allowed</label
        >
        <label class="flex items-center gap-2 font-normal"
          ><input type="checkbox" class="!w-auto" formControlName="whatsAppAllowed" />WhatsApp
          allowed</label
        >
      </div>
      <p id="customer-balance-help" class="field-help sm:col-span-3">
        @if (customerId()) {
          The opening balance cannot be changed here; corrections belong to the opening-balances
          module.
        } @else {
          Saving creates the customer's opening-balance statement line and, for Cash + Monthly
          customers, this year's balance row.
        }
      </p>
      @if (submitted() && form.invalid) {
        <p class="field-error sm:col-span-3" role="alert">
          Complete the highlighted entries: name, M-Pesa name, tel number (10 digits starting with
          0), estate, payment period, charges (more than 0, 2 decimals) and first payment month are
          required. Tel numbers must be unused, and a new account date must be in the current year,
          not in the future.
        </p>
      }
      @if (error()) {
        <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-3">
          <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
          @if (conflict()) {
            <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">
              Load latest values
            </button>
          }
        </div>
      }
    </form>
    <div dialog-actions>
      @if (canWrite()) {
        <button
          type="button"
          class="secondary mr-auto"
          [disabled]="busy() || conflict()"
          (click)="save(true)"
        >
          Save and add another
        </button>
        <button
          type="submit"
          form="customer-form"
          class="primary"
          [disabled]="busy() || conflict()"
        >
          {{ busy() ? 'Saving…' : 'Save' }}
        </button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">
          Cancel
        </button>
      } @else {
        <button type="button" class="primary" (click)="closed.emit()">Close</button>
      }
    </div>
  </app-dialog>`,
})
export class CustomerDialogComponent {
  private readonly customers = inject(CustomersService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly customer = input<Customer | null>(null);
  readonly canWrite = input(false);
  /** M21: messages.send — shows "Send by SMS" for a customer who has a system account number. */
  readonly canSend = input(false);
  readonly systemAccountNo = signal<string | null>(null);
  private readonly automation = inject(AutomationService);
  readonly saved = output<Customer>();
  readonly closed = output<void>();
  readonly months = MONTHS;
  readonly pickupDays = PICKUP_DAYS;
  readonly periods = PERIODS;
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  readonly customerId = signal<number | null>(null);
  readonly account = signal('');
  readonly currentBalance = signal(0);
  readonly estates = signal<Estate[]>([]);
  readonly estatesLoading = signal(false);
  private readonly loaded = signal<Customer | null>(null);
  readonly selectedEstate = signal<number | null>(null);
  private original: CustomerInput | null = null;
  /** Server today (Nairobi): an account date must fall in [1 Jan this year, today]; edits only when the date changes. */
  readonly dateBounds = signal<{ min: string; max: string } | null>(null);
  readonly phoneNote = signal<{ contact1: string; contact2: string }>({
    contact1: '',
    contact2: '',
  });
  /** M28: a stored number another customer also has; a warning only, saving stays allowed. */
  readonly sharedNote = signal<{ contact1: string; contact2: string }>({
    contact1: '',
    contact2: '',
  });
  readonly phoneFormat = PHONE_FORMAT;
  private originalPhones: string[] = [];
  /** M28: 0 + 9 digits (07…, 01…); an unchanged stored number is accepted as it is. */
  private readonly phoneRule = (control: AbstractControl): ValidationErrors | null => {
    const value = ((control.value as string) ?? '').trim();
    return !value || this.originalPhones.includes(value) || phoneKey(value)
      ? null
      : { format: true };
  };
  private readonly accountDateRule = (control: AbstractControl): ValidationErrors | null => {
    const bounds = this.dateBounds();
    const value = control.value as string;
    if (!bounds || !value || (this.original && value === this.original.accountDate)) return null;
    return value < bounds.min
      ? { earlyDate: true }
      : value > bounds.max
        ? { futureDate: true }
        : null;
  };
  private readonly differentPhones = (control: AbstractControl): ValidationErrors | null => {
    const value = ((control.value as string) ?? '').trim();
    const other = ((control.parent?.get('contact1')?.value as string) ?? '').trim();
    return value && (phoneKey(value) ?? value) === (phoneKey(other) ?? other)
      ? { same: true }
      : null;
  };

  readonly form = new FormGroup({
    name: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(100), Validators.pattern(/\S/)],
    }),
    mpesaName: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(255), Validators.pattern(/\S/)],
    }),
    contact1: new FormControl('', {
      nonNullable: true,
      validators: [
        Validators.required,
        Validators.maxLength(16),
        Validators.pattern(/\S/),
        this.phoneRule,
      ],
    }),
    contact2: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(16), this.differentPhones, this.phoneRule],
    }),
    status: new FormControl('Active', { nonNullable: true, validators: [Validators.required] }),
    accountDate: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, this.accountDateRule],
    }),
    category: new FormControl('Cash', { nonNullable: true, validators: [Validators.required] }),
    estateId: new FormControl<number | null>(null, [Validators.required]),
    houseNo: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(45)] }),
    road: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(150)] }),
    paymentPeriod: new FormControl<number | null>(1, [Validators.required]),
    charges: new FormControl<number | null>(null, [
      Validators.required,
      Validators.min(0.01),
      twoDecimals,
    ]),
    previousPayDate: new FormControl('', { nonNullable: true }),
    openingBalance: new FormControl<number | null>(0, [Validators.required, twoDecimals]),
    smsAllowed: new FormControl(true, { nonNullable: true }),
    whatsAppAllowed: new FormControl(false, { nonNullable: true }),
    firstPaymentMonth: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required],
    }),
    idNo: new FormControl('', {
      nonNullable: true,
      validators: [Validators.maxLength(30), Validators.pattern(/^[A-Za-z0-9/\- ]*$/)],
    }),
    /** M33: create only; the account date's year or the next one. */
    firstPaymentYear: new FormControl<number | null>(null),
    /** M33: "" = not set. */
    pickupDay: new FormControl('', { nonNullable: true }),
  });

  private readonly accountYear = signal<number | null>(null);
  private readonly fpMonth = signal('');
  private readonly fpYear = signal<number | null>(null);
  readonly yearOptions = computed(() => {
    const y = this.accountYear();
    return y ? [y, y + 1] : [];
  });
  readonly billingStarts = computed(() =>
    this.fpMonth() && this.fpYear() ? `${this.fpMonth()} ${this.fpYear()}` : '',
  );

  // Keep an unchanged legacy value (e.g. category "Invoice") selectable on edit.
  readonly statusOptions = computed(() => {
    const s = this.loaded()?.status;
    return s && !STATUSES.includes(s) ? [...STATUSES, s] : STATUSES;
  });
  readonly categoryOptions = computed(() => {
    const c = this.loaded()?.category;
    return c && !CATEGORIES.includes(c) ? [...CATEGORIES, c] : CATEGORIES;
  });
  readonly houseCodeNote = computed(() => {
    const current = this.loaded();
    const estateId = this.selectedEstate();
    if (current && (current.estateId ?? null) === estateId) return current.houseCode;
    const estate = this.estates().find((e) => e.id === estateId);
    return estate
      ? `${estate.code} + next number (${estate.startNo}), assigned on save`
      : 'house code assigned on save';
  });

  /** The estate picker's choice goes into the form like a typed value (dirty, so a new customer's charges follow the estate). */
  pickEstate(id: number | null): void {
    const control = this.form.controls.estateId;
    control.markAsDirty();
    control.markAsTouched();
    control.setValue(id);
  }

  /** M33: a first payment month before the account date's month means next year (e.g. registered December, first payment January). */
  private defaultYear(): void {
    if (this.customerId() !== null) return;
    const date = this.form.controls.accountDate.value;
    const month = this.form.controls.firstPaymentMonth.value;
    const year = Number(date?.slice(0, 4));
    this.accountYear.set(year || null);
    if (!year || !month) return;
    const index = MONTHS.indexOf(month) + 1;
    const accountMonth = Number(date.slice(5, 7));
    this.form.controls.firstPaymentYear.setValue(index > 0 && index < accountMonth ? year + 1 : year);
  }

  constructor() {
    this.form.controls.accountDate.valueChanges.subscribe(() => this.defaultYear());
    this.form.controls.firstPaymentMonth.valueChanges.subscribe((m) => {
      this.fpMonth.set(m);
      this.defaultYear();
    });
    this.form.controls.firstPaymentYear.valueChanges.subscribe((y) => this.fpYear.set(y));
    effect(() => {
      if (this.open()) {
        const customer = this.customer();
        untracked(() => void this.load(customer));
      }
    });
    this.form.controls.estateId.valueChanges.subscribe((id) => {
      this.selectedEstate.set(id);
      // Desktop: a new customer's charges default from the chosen estate; existing customers keep theirs.
      const estate = this.estates().find((e) => e.id === id);
      if (estate && this.customerId() === null && this.form.controls.estateId.dirty)
        this.form.controls.charges.setValue(estate.charges);
    });
    // An earlier "already used" note no longer applies once the number is edited; it is re-checked on leaving the field.
    this.form.controls.contact1.valueChanges.subscribe(() => {
      this.phoneNote.update((n) => ({ ...n, contact1: '' }));
      this.form.controls.contact2.updateValueAndValidity({ emitEvent: false });
    });
    this.form.controls.contact2.valueChanges.subscribe(() =>
      this.phoneNote.update((n) => ({ ...n, contact2: '' })),
    );
  }

  /** Owner rule: a tel number used by any other customer (as tel or second tel) is refused. The server checks again on save. */
  async checkPhone(field: 'contact1' | 'contact2'): Promise<void> {
    const control = this.form.controls[field];
    // M28: numbers are saved in 07 form; +254 / 254 / a missing leading 0 are rewritten on leaving the field.
    const typed = control.value.trim();
    const key = phoneKey(typed);
    if (this.canWrite() && key && key !== typed && !this.originalPhones.includes(typed))
      control.setValue(key);
    const number = control.value.trim();
    if (
      !this.canWrite() ||
      !number ||
      control.hasError('maxlength') ||
      control.hasError('format') ||
      this.originalPhones.includes(number)
    )
      return;
    try {
      const result = await this.customers.phoneCheck(number, this.customerId());
      if (control.value.trim() !== number || !result.inUse) return; // edited meanwhile, or free
      this.phoneNote.update((n) => ({
        ...n,
        [field]: `Already used by customer ${result.account} (${result.name}).`,
      }));
      control.setErrors({ ...(control.errors ?? {}), inUse: true });
      control.markAsTouched();
    } catch {
      /* not decisive: the save is checked by the server */
    }
  }

  formatError(name: 'contact1' | 'contact2'): boolean {
    const c = this.form.controls[name];
    return c.hasError('format') && (c.touched || this.submitted());
  }

  /** M28: warn (not block) when a stored number is also on another customer. */
  private async checkShared(customer: Customer): Promise<void> {
    for (const field of ['contact1', 'contact2'] as const) {
      const number = (customer[field] ?? '').trim();
      if (!number) continue;
      try {
        const result = await this.customers.phoneCheck(number, customer.id);
        if (result.inUse && this.customerId() === customer.id)
          this.sharedNote.update((n) => ({
            ...n,
            [field]: `This number is also on customer ${result.account} (${result.name}). Fix one of them.`,
          }));
      } catch {
        /* a warning only */
      }
    }
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  copyName(): void {
    this.form.controls.mpesaName.setValue(this.form.controls.name.value.trim().toUpperCase());
    this.form.controls.mpesaName.markAsDirty();
  }

  private async load(customer: Customer | null): Promise<void> {
    this.error.set('');
    this.conflict.set(false);
    this.submitted.set(false);
    this.loaded.set(customer);
    this.customerId.set(customer?.id ?? null);
    this.account.set(customer?.account ?? '');
    this.currentBalance.set(customer?.currentBalance ?? 0);
    this.systemAccountNo.set(customer?.systemAccountNo ?? null);
    this.original = customer ? this.toInput(customer) : null;
    this.originalPhones = customer
      ? [customer.contact1, customer.contact2].map((p) => (p ?? '').trim()).filter((p) => p)
      : [];
    this.phoneNote.set({ contact1: '', contact2: '' });
    this.sharedNote.set({ contact1: '', contact2: '' });
    if (customer && this.canWrite()) void this.checkShared(customer);
    if (customer)
      this.form.reset({
        name: customer.name,
        mpesaName: customer.mpesaName ?? '',
        contact1: customer.contact1,
        contact2: customer.contact2,
        status: customer.status,
        accountDate: day(customer.accountDate),
        category: customer.category,
        estateId: customer.estateId,
        houseNo: customer.houseNo,
        road: customer.road ?? '',
        paymentPeriod: customer.paymentPeriod,
        charges: customer.charges,
        previousPayDate: day(customer.previousPayDate),
        openingBalance: customer.currentBalance,
        smsAllowed: customer.smsAllowed,
        whatsAppAllowed: customer.whatsAppAllowed,
        firstPaymentMonth: customer.firstPaymentMonth,
        idNo: customer.idNo ?? '',
        pickupDay: customer.pickupDay ?? '',
      });
    else
      this.form.reset({
        accountDate: localDay(),
        previousPayDate: localDay(),
        status: 'Active',
        category: 'Cash',
        estateId: null,
        paymentPeriod: 1,
        charges: null,
        openingBalance: 0,
        smsAllowed: true,
        whatsAppAllowed: false,
        idNo: '',
        pickupDay: '',
      });
    this.selectedEstate.set(customer?.estateId ?? null);
    if (this.canWrite()) this.form.enable();
    else this.form.disable();
    if (!this.canWrite()) {
      // Read-only viewers do not load estate options; show the customer's own estate.
      this.estates.set(
        customer?.estateId
          ? [
              {
                id: customer.estateId,
                code: customer.houseCode,
                name: customer.estateName ?? '',
                startNo: 0,
                charges: 0,
              },
            ]
          : [],
      );
      return;
    }
    this.estatesLoading.set(true);
    try {
      // Defaults are also loaded for edits: they carry the server date that bounds a changed account date.
      const [estates, defaults] = await Promise.all([
        this.customers.estateOptions(),
        this.customers.defaults(),
      ]);
      this.estates.set(estates);
      const today = day(defaults.today);
      this.dateBounds.set({ min: today.slice(0, 4) + '-01-01', max: today });
      this.form.controls.accountDate.updateValueAndValidity({ emitEvent: false });
      if (defaults && this.customerId() === null) {
        this.account.set(defaults.nextAccount);
        this.form.patchValue({
          accountDate: day(defaults.today),
          previousPayDate: day(defaults.today),
          firstPaymentMonth: defaults.firstPaymentMonth,
        });
      }
    } catch (error) {
      this.error.set(
        error instanceof ApiError ? error.message : 'Customer form data could not be loaded.',
      );
    } finally {
      this.estatesLoading.set(false);
    }
  }

  private toInput(c: Customer): CustomerInput {
    return {
      name: c.name,
      mpesaName: c.mpesaName ?? '',
      contact1: c.contact1,
      contact2: c.contact2,
      status: c.status,
      accountDate: day(c.accountDate),
      category: c.category,
      estateId: c.estateId,
      houseNo: c.houseNo,
      road: c.road ?? '',
      paymentPeriod: c.paymentPeriod ?? 0,
      charges: c.charges,
      previousPayDate: day(c.previousPayDate) || null,
      openingBalance: c.currentBalance,
      smsAllowed: c.smsAllowed,
      whatsAppAllowed: c.whatsAppAllowed,
      firstPaymentMonth: c.firstPaymentMonth,
      idNo: c.idNo ?? '',
      pickupDay: c.pickupDay ?? '',
    };
  }

  async save(addAnother: boolean): Promise<void> {
    if (this.busy() || !this.canWrite() || this.conflict()) return;
    this.submitted.set(true);
    this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const input: CustomerInput = {
      name: v.name.trim(),
      mpesaName: v.mpesaName.trim(),
      contact1: v.contact1.trim(),
      contact2: v.contact2.trim(),
      status: v.status,
      accountDate: v.accountDate,
      category: v.category,
      estateId: v.estateId,
      houseNo: v.houseNo.trim(),
      road: v.road.trim(),
      paymentPeriod: v.paymentPeriod!,
      charges: v.charges!,
      previousPayDate: v.previousPayDate || null,
      openingBalance: v.openingBalance ?? 0,
      smsAllowed: v.smsAllowed,
      whatsAppAllowed: v.whatsAppAllowed,
      firstPaymentMonth: v.firstPaymentMonth,
      idNo: v.idNo.trim(),
      pickupDay: v.pickupDay,
    };
    const id = this.customerId();
    if (id === null) input.firstPaymentYear = v.firstPaymentYear;
    this.busy.set(true);
    try {
      const result =
        id !== null && this.original
          ? await this.customers.update(id, this.original, input)
          : await this.customers.create(input);
      this.saved.emit(result);
      if (addAnother) await this.load(null);
      else this.closed.emit();
      if (id === null)
        this.dialogs.showMessage(
          'Customer created',
          `Customer ${result.account} was created with house code ${result.houseCode || '-'}.`,
        );
    } catch (error) {
      // Entered values stay in the form; nothing is retried automatically.
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(
        failure?.status === 409 && id !== null && /changed since/i.test(failure.detail),
      );
      this.error.set(
        failure?.detail || failure?.message || 'The customer could not be saved. Please try again.',
      );
    } finally {
      this.busy.set(false);
    }
  }

  /** M21: a real SMS through the SMS API, using the ACCOUNT NUMBER template. The server logs every outcome. */
  async sendAccountNumber(): Promise<void> {
    const id = this.customerId();
    const number = this.systemAccountNo();
    if (id === null || !number || this.busy()) return;
    if (
      !(await this.dialogs.confirm(
        'Send account number',
        `SMS ${number} to ${this.loaded()?.name ?? 'this customer'} now? It is a real SMS and may be charged.`,
        'Send',
        'Cancel',
      ))
    )
      return;
    this.busy.set(true);
    try {
      const r = await this.automation.sendAccountNumber(id);
      this.dialogs.showMessage(
        r.sent ? 'Account number sent' : 'Not sent',
        r.sent ? `Sent to ${r.mobile}: "${r.message}"` : r.description,
      );
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.dialogs.showMessage(
        'Not sent',
        failure?.status === 429
          ? 'Too many messages. Wait a minute, then try again.'
          : failure?.detail || failure?.message || 'The SMS could not be sent.',
      );
    } finally {
      this.busy.set(false);
    }
  }

  async reloadLatest(): Promise<void> {
    const id = this.customerId();
    if (id === null || this.busy()) return;
    this.busy.set(true);
    try {
      await this.load(await this.customers.get(id));
      this.error.set('The latest saved values are shown. Enter your changes again, then save.');
    } catch (error) {
      this.error.set(
        error instanceof ApiError && error.status === 404
          ? 'This customer is no longer available.'
          : error instanceof ApiError
            ? error.message
            : 'The customer could not be loaded.',
      );
    } finally {
      this.busy.set(false);
    }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (
      this.canWrite() &&
      this.form.dirty &&
      !(await this.dialogs.confirm(
        'Discard changes?',
        'Your unsaved customer entries will be lost.',
        'Discard',
        'Keep editing',
      ))
    )
      return;
    this.closed.emit();
  }
}
