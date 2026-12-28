import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ApiError, Customer, CustomerInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { AutomationService } from '../automation/automation.service';
import { CustomersService } from '../customers/customers.service';
import { PHONE_FORMAT, phoneKey } from '../customers/phone';

const day = (value: string | null | undefined) => (value ? value.slice(0, 10) : '');

/**
 * Quick fix of a client's name and tel number from the SMS screen. Saves through the normal customer update
 * (PUT /customers/{id} with the values as loaded), so the server applies the same rules, uniqueness check and audit.
 */
@Component({
  selector: 'app-client-quick-edit', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="customerId() !== null" title="Update client" [busy]="busy()" (dismissed)="close()"
      [description]="customer() ? 'Account ' + customer()!.account + ' · ' + (customer()!.estateName || '-') + ' / ' + (customer()!.houseNo || '-') : 'Loading…'">
      <form id="client-quick-edit" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3" novalidate>
        <label>Full name<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1 uppercase" formControlName="name" maxlength="100" autocomplete="off" data-dialog-initial-focus [attr.aria-invalid]="bad('name')" />
          @if (bad('name')) { <span class="field-error">Enter the client name.</span> }
        </label>
        <label>Tel number<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" formControlName="contact1" maxlength="10" inputmode="tel" autocomplete="off" (blur)="checkPhone()"
            [attr.aria-invalid]="bad('contact1') || !!phoneNote()" aria-describedby="client-quick-edit-tel" />
          <span id="client-quick-edit-tel" class="field-error" [class.hidden]="!phoneNote() && !bad('contact1')" role="status">{{ phoneNote() || phoneFormat }}</span>
        </label>
        <label>ID number@if (idRequired()) {<span class="text-red-600" aria-hidden="true"> *</span>}
          <input class="mt-1 uppercase" formControlName="idNo" maxlength="11" autocomplete="off" [attr.aria-invalid]="bad('idNo')" />
          @if (bad('idNo')) { <span class="field-error">{{ form.controls.idNo.hasError('required') ? 'Enter the ID number.' : 'Up to 11 letters, digits, / or -.' }}</span> }
        </label>
        @if (error()) { <p role="alert" class="text-sm text-red-800">{{ error() }}</p> }
      </form>
      <div dialog-actions class="flex justify-end gap-2">
        @if (conflict()) { <button type="button" class="secondary mr-auto" [disabled]="busy()" (click)="load()">Load latest values</button> }
        <button type="submit" form="client-quick-edit" class="primary" [disabled]="busy() || !customer() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Cancel</button>
      </div>
    </app-dialog>
  `
})
export class ClientQuickEditComponent {
  private readonly customers = inject(CustomersService);
  private readonly automation = inject(AutomationService);
  /** Company setting "Require ID number"; the server enforces it on save either way. */
  readonly idRequired = signal(false);
  /** The client to edit; null keeps the dialog closed. */
  readonly customerId = input<number | null>(null);
  readonly saved = output<Customer>();
  readonly closed = output<void>();
  readonly customer = signal<Customer | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly phoneNote = signal('');
  readonly submitted = signal(false);
  readonly phoneFormat = PHONE_FORMAT;
  private original: CustomerInput | null = null;
  private ticket = 0;
  /** 0 + 9 digits; the stored number is accepted unchanged even if it is in an older form. */
  private readonly phoneRule = (control: AbstractControl): ValidationErrors | null => {
    const value = ((control.value as string) ?? '').trim();
    return !value || value === (this.original?.contact1 ?? '').trim() || phoneKey(value) ? null : { format: true };
  };
  readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(100), Validators.pattern(/\S/)] }),
    contact1: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(10), Validators.pattern(/\S/), this.phoneRule] }),
    idNo: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(11), Validators.pattern(/^[A-Za-z0-9/\- ]*$/)] })
  });

  constructor() {
    effect(() => { const id = this.customerId(); untracked(() => { if (id !== null) void this.load(); else this.reset(); }); });
  }

  bad(name: 'name' | 'contact1' | 'idNo'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }

  async load(): Promise<void> {
    const id = this.customerId(); if (id === null) return;
    this.reset();
    const ticket = ++this.ticket;
    this.busy.set(true); this.form.disable();
    try {
      const [c, settings] = await Promise.all([this.customers.get(id), this.automation.settings().catch(() => null)]);
      if (ticket !== this.ticket) return;
      this.original = {
        name: c.name, mpesaName: c.mpesaName ?? '', contact1: c.contact1, contact2: c.contact2, status: c.status, accountDate: day(c.accountDate),
        category: c.category, estateId: c.estateId, houseNo: c.houseNo, road: c.road ?? '', paymentPeriod: c.paymentPeriod ?? 0, charges: c.charges,
        previousPayDate: day(c.previousPayDate) || null, openingBalance: c.currentBalance, smsAllowed: c.smsAllowed, whatsAppAllowed: c.whatsAppAllowed,
        firstPaymentMonth: c.firstPaymentMonth, idNo: c.idNo ?? ''
      };
      this.customer.set(c);
      this.form.enable();
      this.idRequired.set(settings?.requireIdNo ?? false);
      const idControl = this.form.controls.idNo;
      idControl.setValidators([Validators.maxLength(11), Validators.pattern(/^[A-Za-z0-9/\- ]*$/), ...(this.idRequired() ? [Validators.required, Validators.pattern(/\S/)] : [])]);
      // Stored +254 / 254 numbers are shown (and saved) in 07 form so they fit the 10-digit field.
      this.form.reset({ name: c.name, contact1: phoneKey(c.contact1) ?? c.contact1 ?? '', idNo: c.idNo ?? '' });
    } catch (e) {
      if (ticket === this.ticket) this.error.set(e instanceof ApiError && e.status === 404 ? 'This client is no longer available.' : this.text(e, 'The client could not be loaded.'));
    } finally { if (ticket === this.ticket) this.busy.set(false); }
  }

  /** Rewrites +254 / 254 / a missing 0 into 07 form and warns when another client already has the number. */
  async checkPhone(): Promise<void> {
    const control = this.form.controls.contact1; const id = this.customerId();
    const typed = control.value.trim(); const key = phoneKey(typed); const stored = (this.original?.contact1 ?? '').trim();
    this.phoneNote.set('');
    if (key && key !== typed && typed !== stored) control.setValue(key);
    const number = control.value.trim();
    if (id === null || !number || number === stored || control.invalid) return;
    try {
      const result = await this.customers.phoneCheck(number, id);
      if (control.value.trim() !== number || !result.inUse) return;
      this.phoneNote.set(`Already used by customer ${result.account} (${result.name}).`);
      control.setErrors({ ...(control.errors ?? {}), inUse: true }); control.markAsTouched();
    } catch { /* not decisive: the server checks again on save */ }
  }

  async save(): Promise<void> {
    const id = this.customerId(); const original = this.original;
    if (this.busy() || this.conflict() || id === null || !original) return;
    this.submitted.set(true); this.error.set(''); this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const changes: CustomerInput = { ...original, name: v.name.trim(), contact1: v.contact1.trim(), idNo: v.idNo.trim() };
    if (changes.name === original.name && changes.contact1 === original.contact1 && changes.idNo === original.idNo) { this.close(); return; }
    this.busy.set(true);
    try {
      const result = await this.customers.update(id, original, changes);
      this.saved.emit(result); this.closed.emit();
    } catch (e) {
      const failure = e instanceof ApiError ? e : null;
      this.conflict.set(failure?.status === 409 && /changed since/i.test(failure.detail));
      this.error.set(this.text(e, 'The client could not be saved. Please try again.'));
    } finally { this.busy.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(); }

  private reset(): void {
    this.ticket++; this.customer.set(null); this.original = null; this.error.set(''); this.conflict.set(false);
    this.phoneNote.set(''); this.submitted.set(false); this.busy.set(false); this.form.reset({ name: '', contact1: '', idNo: '' });
  }
  private text(e: unknown, fallback: string): string { return e instanceof ApiError ? e.detail || e.message : fallback; }
}
