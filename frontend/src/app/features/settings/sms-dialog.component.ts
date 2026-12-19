import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, SmsSettings, SmsSettingsInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { SettingsService } from './settings.service';

/** Port of desktop Frm/Communication/Settings/SmsSettings (GSM modem + SMS API). The API key is write-only. */
@Component({
  selector: 'app-sms-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()" title="SMS settings" description="SMS API and GSM modem settings for this company.">
      <form id="sms-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-3" novalidate>
        <label class="sm:col-span-2">SMS API address<input class="mt-1" type="url" formControlName="apiAddress" maxlength="100" autocomplete="off" data-dialog-initial-focus /></label>
        <label>Sender id<input class="mt-1" formControlName="senderId" maxlength="100" autocomplete="off" /></label>
        <label class="sm:col-span-2">SMS API key
          <input class="mt-1" type="password" formControlName="newApiKey" maxlength="63" autocomplete="new-password"
            [placeholder]="!current()?.apiKeyEditable && current() ? 'Can only be changed after the server key cipher is configured' : current()?.apiKeySet ? 'Saved — leave empty to keep, or type a new key to replace' : 'Not set'" />
        </label>
        <label>Partner id<input class="mt-1" formControlName="partnerId" maxlength="100" autocomplete="off" /></label>
        <label>COM port<input class="mt-1" formControlName="comNo" maxlength="55" autocomplete="off" /></label>
        <label>Baud<input class="mt-1 text-right" type="number" min="0" step="1" formControlName="baud" [attr.aria-invalid]="invalid('baud')" /></label>
        <label>GSM timeout<input class="mt-1 text-right" type="number" min="0" step="1" formControlName="gsmTimeOut" [attr.aria-invalid]="invalid('gsmTimeOut')" /></label>
        <label>Mode<input class="mt-1 text-right" type="number" min="0" step="1" formControlName="mode" [attr.aria-invalid]="invalid('mode')" /></label>
        <label>Pin<input class="mt-1 text-right" type="number" min="0" step="1" formControlName="pin" [attr.aria-invalid]="invalid('pin')" /></label>
        <label>WhatsApp test number<input class="mt-1" formControlName="whatsApp" maxlength="13" inputmode="tel" placeholder="2547…" [attr.aria-invalid]="invalid('whatsApp')" /></label>
        @if (submitted() && form.invalid) {
          <p class="field-error sm:col-span-3" role="alert">Numbers cannot be negative; the WhatsApp number must be digits in 254… format (no leading 0).</p>
        }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-3">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        <button type="submit" form="sms-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class SmsDialogComponent {
  private readonly settings = inject(SettingsService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly sms = input<SmsSettings | null>(null);
  readonly saved = output<SmsSettings>();
  readonly closed = output<void>();
  readonly current = signal<SmsSettings | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);

  readonly form = new FormGroup({
    apiAddress: new FormControl('', { nonNullable: true }), senderId: new FormControl('', { nonNullable: true }),
    newApiKey: new FormControl('', { nonNullable: true }), partnerId: new FormControl('', { nonNullable: true }),
    comNo: new FormControl('', { nonNullable: true }),
    baud: new FormControl<number | null>(null, [Validators.min(0)]), gsmTimeOut: new FormControl<number | null>(null, [Validators.min(0)]),
    mode: new FormControl<number | null>(null, [Validators.min(0)]), pin: new FormControl<number | null>(null, [Validators.min(0)]),
    whatsApp: new FormControl('', { nonNullable: true, validators: [Validators.pattern(/^(|[1-9]\d{0,12})$/)] })
  });

  constructor() {
    effect(() => { if (this.open()) { const s = this.sms(); untracked(() => this.fill(s)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  private fill(s: SmsSettings | null): void {
    this.current.set(s); this.error.set(''); this.conflict.set(false); this.submitted.set(false);
    this.form.reset(s ? { ...s, newApiKey: '' } : {});
    if (s && !s.apiKeyEditable) this.form.controls.newApiKey.disable(); else this.form.controls.newApiKey.enable();
  }

  async save(): Promise<void> {
    if (this.busy() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const input: SmsSettingsInput = { ...v, apiAddress: v.apiAddress.trim(), whatsApp: v.whatsApp.trim(), newApiKey: v.newApiKey ? v.newApiKey : null };
    this.busy.set(true);
    try {
      const result = await this.settings.saveSms(this.current()?.version ?? null, input);
      this.saved.emit(result);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && /changed since/i.test(failure.detail));
      this.error.set(failure?.detail || failure?.message || 'The SMS settings could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const latest = await this.settings.sms();
      this.fill(latest);
      if (latest) this.saved.emit(latest);
      this.error.set('The latest saved values are shown. Enter your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The SMS settings could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved settings will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
