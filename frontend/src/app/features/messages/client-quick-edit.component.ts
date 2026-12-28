import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ApiError, Customer } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { AutomationService } from '../automation/automation.service';
import { CustomersService } from '../customers/customers.service';
import { PHONE_FORMAT, phoneKey } from '../customers/phone';

/**
 * Quick fix of a client's tel number (and name) from the SMS screen. Saves through PUT /customers/{id}/contact, which
 * changes and checks only the number, the name and a missing ID number; the rest of the customer row is left alone.
 */
@Component({
  selector: 'app-client-quick-edit', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="customerId() !== null" title="Update client" [busy]="busy()" (dismissed)="close()"
      [description]="customer() ? 'Account ' + customer()!.account + ' · ' + (customer()!.estateName || '-') + ' / ' + (customer()!.houseNo || '-') : 'Loading…'">
      <form id="client-quick-edit" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3" novalidate>
        <label>Full name
          <input class="mt-1 uppercase" formControlName="name" maxlength="100" autocomplete="off" />
        </label>
        <label>Tel number<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" formControlName="contact1" maxlength="10" inputmode="tel" autocomplete="off" data-dialog-initial-focus (blur)="checkPhone()"
            [attr.aria-invalid]="bad('contact1') || !!phoneNote()" aria-describedby="client-quick-edit-tel" />
          <span id="client-quick-edit-tel" class="field-error" [class.hidden]="!phoneNote() && !bad('contact1')" role="status">{{ phoneNote() || phoneFormat }}</span>
        </label>
        @if (idNeeded()) {
          <label>ID number<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1 uppercase" formControlName="idNo" maxlength="11" autocomplete="off" [attr.aria-invalid]="bad('idNo')" />
            @if (bad('idNo')) { <span class="field-error">{{ form.controls.idNo.hasError('required') ? 'Enter the ID number.' : 'Up to 11 letters, digits, / or -.' }}</span> }
          </label>
        }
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
  /** The client to edit; null keeps the dialog closed. */
  readonly customerId = input<number | null>(null);
  readonly saved = output<Customer>();
  readonly closed = output<void>();
  readonly customer = signal<Customer | null>(null);
  /** Shown only when the company requires an ID number and this client has none. */
  readonly idNeeded = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly phoneNote = signal('');
  readonly submitted = signal(false);
  readonly phoneFormat = PHONE_FORMAT;
  private storedTel = '';
  private ticket = 0;
  private readonly phoneRule = (control: AbstractControl): ValidationErrors | null =>
    phoneKey(((control.value as string) ?? '').trim()) ? null : { format: true };
  private readonly idRules = [Validators.required, Validators.pattern(/\S/), Validators.maxLength(11), Validators.pattern(/^[A-Za-z0-9/\- ]*$/)];
  readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true }),
    contact1: new FormControl('', { nonNullable: true, validators: [Validators.required, this.phoneRule] }),
    idNo: new FormControl('', { nonNullable: true })
  });

  constructor() {
    effect(() => { const id = this.customerId(); untracked(() => { if (id !== null) void this.load(); else this.reset(); }); });
  }

  bad(name: 'contact1' | 'idNo'): boolean { const c = this.form.controls[name]; return c.invalid && (c.touched || this.submitted()); }

  async load(): Promise<void> {
    const id = this.customerId(); if (id === null) return;
    this.reset();
    const ticket = ++this.ticket;
    this.busy.set(true); this.form.disable();
    try {
      const [c, settings] = await Promise.all([this.customers.get(id), this.automation.settings().catch(() => null)]);
      if (ticket !== this.ticket) return;
      this.customer.set(c); this.storedTel = (c.contact1 ?? '').trim();
      this.idNeeded.set(!!settings?.requireIdNo && !(c.idNo ?? '').trim());
      this.form.controls.idNo.setValidators(this.idNeeded() ? this.idRules : null);
      this.form.enable();
      // A stored +254 / 254 number is shown in 07 form so it fits the 10-digit field.
      this.form.reset({ name: c.name, contact1: phoneKey(c.contact1) ?? c.contact1 ?? '', idNo: '' });
    } catch (e) {
      if (ticket === this.ticket) this.error.set(e instanceof ApiError && e.status === 404 ? 'This client is no longer available.' : this.text(e, 'The client could not be loaded.'));
    } finally { if (ticket === this.ticket) this.busy.set(false); }
  }

  /** Rewrites a number without its leading 0 into 07 form and warns when another client already has it. */
  async checkPhone(): Promise<void> {
    const control = this.form.controls.contact1; const id = this.customerId();
    const typed = control.value.trim(); const key = phoneKey(typed);
    this.phoneNote.set('');
    if (key && key !== typed) control.setValue(key);
    const number = control.value.trim();
    if (id === null || !key || number === (phoneKey(this.storedTel) ?? this.storedTel)) return;
    try {
      const result = await this.customers.phoneCheck(number, id);
      if (control.value.trim() !== number || !result.inUse) return;
      this.phoneNote.set(`Already used by customer ${result.account} (${result.name}).`);
      control.setErrors({ ...(control.errors ?? {}), inUse: true }); control.markAsTouched();
    } catch { /* not decisive: the server checks again on save */ }
  }

  async save(): Promise<void> {
    const id = this.customerId(); const c = this.customer();
    if (this.busy() || this.conflict() || id === null || !c) return;
    this.submitted.set(true); this.error.set(''); this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const name = v.name.trim(); const tel = v.contact1.trim(); const idNo = this.idNeeded() ? v.idNo.trim() : null;
    if ((!name || name === c.name) && tel === this.storedTel && !idNo) { this.close(); return; }
    this.busy.set(true);
    try {
      const result = await this.customers.updateContact(id, { originalContact1: this.storedTel, contact1: tel, name, idNo });
      this.saved.emit(result); this.closed.emit();
    } catch (e) {
      this.conflict.set(e instanceof ApiError && e.status === 409);
      this.error.set(this.text(e, 'The client could not be saved. Please try again.'));
    } finally { this.busy.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(); }

  private reset(): void {
    this.ticket++; this.customer.set(null); this.storedTel = ''; this.idNeeded.set(false); this.error.set(''); this.conflict.set(false);
    this.phoneNote.set(''); this.submitted.set(false); this.busy.set(false); this.form.reset({ name: '', contact1: '', idNo: '' });
  }
  private text(e: unknown, fallback: string): string { return e instanceof ApiError ? e.detail || e.message : fallback; }
}
