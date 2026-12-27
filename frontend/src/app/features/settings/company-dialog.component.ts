import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, CompanySettings, CompanySettingsInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { SettingsService } from './settings.service';

export type CompanySection = 'header' | 'messaging';
const LOGO_MAX = 1024 * 1024;
const LOGO_TYPES = ['image/png', 'image/jpeg', 'image/bmp'];

/**
 * Port of desktop Frm/Estate/CompanyDetail, split into two modals over the same row: the company header (name, address, contact,
 * email, footers, logo) and WhatsApp & payments (switches, URLs, instance, number, write-only API key). Each save sends the
 * whole row as last loaded plus the section's changes; the server rejects it with 409 if the row changed since.
 */
@Component({
  selector: 'app-company-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()"
      [title]="section() === 'header' ? (current() ? 'Company header' : 'Create company details') : 'WhatsApp & payments'"
      [description]="section() === 'header' ? 'Shown on receipts, statements and reports.' : 'Messaging and M-Pesa options for this company.'">
      <form id="company-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        @if (section() === 'header') {
          <label class="sm:col-span-2">Company name<input class="mt-1 uppercase" formControlName="name" maxlength="255" autocomplete="off" data-dialog-initial-focus [attr.aria-invalid]="invalid('name')" /></label>
          <label class="sm:col-span-2">Address<input class="mt-1 uppercase" formControlName="address" maxlength="110" autocomplete="off" [attr.aria-invalid]="invalid('address')" /></label>
          <label>Contact (tel)<input class="mt-1" formControlName="contact" maxlength="50" autocomplete="off" [attr.aria-invalid]="invalid('contact')" /></label>
          <label>Email<input class="mt-1" type="email" formControlName="email" maxlength="100" autocomplete="off" [attr.aria-invalid]="invalid('email')" /></label>
          <label>Till / paybill (LNM)<input class="mt-1" formControlName="lnm" maxlength="30" autocomplete="off" /></label>
          <label class="flex items-center gap-2 self-end pb-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="currentMonthAsStartMonth" />Current month as start month (new customers)</label>
          <label class="sm:col-span-2">Footer 1<input class="mt-1" formControlName="footer1" maxlength="2000" autocomplete="off" /></label>
          <label class="sm:col-span-2">Footer 2<input class="mt-1" formControlName="footer2" maxlength="2000" autocomplete="off" /></label>
          <div class="flex flex-wrap items-center gap-3 sm:col-span-2">
            <div class="flex h-20 w-32 items-center justify-center overflow-hidden rounded border border-slate-300 bg-slate-50">
              @if (logoPreview()) { <img [src]="logoPreview()" alt="New logo preview" class="max-h-full max-w-full object-contain" /> }
              @else if (current()?.hasLogo) { <img [src]="logoUrl()" alt="Current logo" class="max-h-full max-w-full object-contain" /> }
              @else { <span class="text-xs text-slate-500">No logo</span> }
            </div>
            <label class="secondary-button cursor-pointer rounded border border-slate-300 px-3 py-1.5 text-sm font-semibold hover:bg-slate-50">
              {{ current()?.hasLogo || logoPreview() ? 'Replace logo' : 'Choose logo' }}
              <input type="file" class="sr-only" accept="image/png,image/jpeg,image/bmp" (change)="pickLogo($event)" [disabled]="busy()" />
            </label>
            <span class="field-help">PNG, JPEG or BMP, up to 1 MB.@if (!current()) { A logo is required to create the company details. }</span>
          </div>
        } @else {
          <fieldset class="grid gap-2 sm:col-span-2 sm:grid-cols-2">
            <legend class="sr-only">Options</legend>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="useSmsGatewayApp" />Use SMS gateway (turns WhatsApp off)</label>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="enableWhatsApp" />Enable WhatsApp</label>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="useWhatApi" />Use WhatsApp API</label>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="sendPaymentReceipt" />Send receipts for automatic matches</label>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="manualMatchReceipt" />Send receipts when matching by hand</label>
            <p class="field-help sm:col-span-2">Receipts need an SMS template titled PAYMENT RECEIPT (Messages › Message templates).</p>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="autoClear" />Auto clear</label>
            <label class="flex items-center gap-2 font-normal"><input type="checkbox" class="!w-auto" formControlName="mpesaApi" />M-Pesa API</label>
          </fieldset>
          <label class="sm:col-span-2">WhatsApp API URL<input class="mt-1" type="url" formControlName="whatApiBaseUrl" maxlength="150" autocomplete="off" data-dialog-initial-focus /></label>
          <label>WhatsApp instance<input class="mt-1" formControlName="instanceName" maxlength="50" autocomplete="off" /></label>
          <label>WhatsApp number<input class="mt-1" formControlName="senderNo" maxlength="50" autocomplete="off" inputmode="tel" /></label>
          <label class="sm:col-span-2">WhatsApp API key
            <input class="mt-1" type="password" formControlName="newWhatApiKey" maxlength="150" autocomplete="new-password"
              [placeholder]="current()?.whatApiKeySet ? 'Saved — leave empty to keep, or type a new key to replace' : 'Not set'" />
          </label>
          <label class="sm:col-span-2">M-Pesa API URL<input class="mt-1" type="url" formControlName="serverUrl" maxlength="150" autocomplete="off" /></label>
          <p class="field-help sm:col-span-2">Stored keys are never shown. Authorizing WhatsApp and sending test messages are separate actions.</p>
        }
        @if (submitted() && form.invalid) {
          <p class="field-error sm:col-span-2" role="alert">Name, address and contact are required; check the email address.</p>
        }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        <button type="submit" form="company-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class CompanyDialogComponent {
  private readonly settings = inject(SettingsService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly section = input<CompanySection>('header');
  readonly company = input<CompanySettings | null>(null);
  readonly logoUrl = input('');
  readonly saved = output<CompanySettings>();
  readonly closed = output<void>();
  readonly current = signal<CompanySettings | null>(null);
  readonly logoPreview = signal('');
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);
  private logoBase64: string | null = null;

  readonly form = new FormGroup({
    name: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(255), Validators.pattern(/\S/)] }),
    address: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(110), Validators.pattern(/\S/)] }),
    contact: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(50), Validators.pattern(/\S/)] }),
    email: new FormControl('', { nonNullable: true, validators: [Validators.email, Validators.maxLength(100)] }),
    footer1: new FormControl('', { nonNullable: true }), footer2: new FormControl('', { nonNullable: true }),
    lnm: new FormControl('', { nonNullable: true }),
    sendPaymentReceipt: new FormControl(false, { nonNullable: true }), manualMatchReceipt: new FormControl(false, { nonNullable: true }), autoClear: new FormControl(false, { nonNullable: true }),
    enableWhatsApp: new FormControl(false, { nonNullable: true }), mpesaApi: new FormControl(false, { nonNullable: true }),
    serverUrl: new FormControl('', { nonNullable: true }), useWhatApi: new FormControl(false, { nonNullable: true }),
    whatApiBaseUrl: new FormControl('', { nonNullable: true }), newWhatApiKey: new FormControl('', { nonNullable: true }),
    instanceName: new FormControl('', { nonNullable: true }), senderNo: new FormControl('', { nonNullable: true }),
    currentMonthAsStartMonth: new FormControl(false, { nonNullable: true }), useSmsGatewayApp: new FormControl(false, { nonNullable: true })
  });

  constructor() {
    effect(() => { if (this.open()) { const c = this.company(); untracked(() => this.fill(c)); } });
    // Desktop: enabling the SMS gateway switches both WhatsApp options off (the server enforces it too).
    this.form.controls.useSmsGatewayApp.valueChanges.subscribe(on => { if (on) this.form.patchValue({ enableWhatsApp: false, useWhatApi: false }); });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  private fill(c: CompanySettings | null): void {
    this.current.set(c); this.error.set(''); this.conflict.set(false); this.submitted.set(false);
    this.logoBase64 = null; this.logoPreview.set('');
    this.form.reset(c ? { ...c, newWhatApiKey: '' } : { whatApiBaseUrl: 'https://api.apiwap.com/api/v1' });
  }

  pickLogo(event: Event): void {
    const file = (event.target as HTMLInputElement).files?.[0];
    (event.target as HTMLInputElement).value = '';
    if (!file) return;
    if (!LOGO_TYPES.includes(file.type)) { this.error.set('The logo must be a PNG, JPEG or BMP image.'); return; }
    if (file.size > LOGO_MAX) { this.error.set('The logo must be at most 1 MB.'); return; }
    const reader = new FileReader();
    reader.onload = () => {
      const url = String(reader.result);
      this.logoPreview.set(url); this.logoBase64 = url.slice(url.indexOf(',') + 1);
      this.error.set(''); this.form.markAsDirty();
    };
    reader.readAsDataURL(file);
  }

  async save(): Promise<void> {
    if (this.busy() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const c = this.current();
    if (!c && !this.logoBase64) { this.error.set('Choose a logo to create the company details.'); return; }
    const v = this.form.getRawValue();
    const input: CompanySettingsInput = {
      ...v, name: v.name.trim(), address: v.address.trim(), contact: v.contact.trim(), email: v.email.trim(),
      newWhatApiKey: v.newWhatApiKey ? v.newWhatApiKey : null, logoBase64: this.logoBase64
    };
    this.busy.set(true);
    try {
      const result = await this.settings.saveCompany(c?.version ?? null, input);
      this.saved.emit(result);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && /changed since/i.test(failure.detail));
      this.error.set(failure?.detail || failure?.message || 'The company details could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const latest = await this.settings.company();
      this.fill(latest);
      if (latest) this.saved.emit(latest);
      this.error.set('The latest saved values are shown. Enter your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The company details could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved settings will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
