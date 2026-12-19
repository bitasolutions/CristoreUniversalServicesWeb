import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { ApiError, MpesaApiSettings, MpesaApiSettingsInput } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { SettingsService } from './settings.service';

const notBlank = (c: AbstractControl): ValidationErrors | null => typeof c.value === 'string' && c.value.trim() === '' ? { required: true } : null;
const httpUrl = (c: AbstractControl): ValidationErrors | null => {
  const v = typeof c.value === 'string' ? c.value.trim() : '';
  if (!v) return null;
  try { const u = new URL(v); return u.protocol === 'http:' || u.protocol === 'https:' ? null : { url: true }; } catch { return { url: true }; }
};

/**
 * M10 port of desktop Frm/Config/MpesaApiSettings (dbo.tblMpesaApiAuth). Consumer key, consumer secret and the initiator password are
 * write-only: the server never returns them, so they are required only while nothing is stored, and an empty box keeps the saved value.
 */
@Component({
  selector: 'app-mpesa-api-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="cancel()" title="M-Pesa API settings" description="M-Pesa portal API access for this company.">
      <form id="mpesa-api-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3 sm:grid-cols-2" novalidate>
        <label>Consumer key@if (!current()?.keySet) {<span class="text-red-600" aria-hidden="true"> *</span>}
          <input class="mt-1" type="password" formControlName="newKey" maxlength="150" autocomplete="off" data-dialog-initial-focus
            [placeholder]="current()?.keySet ? 'Saved - leave empty to keep' : 'Not set'" [attr.aria-invalid]="invalid('newKey')" />
        </label>
        <label>Consumer secret@if (!current()?.secretSet) {<span class="text-red-600" aria-hidden="true"> *</span>}
          <input class="mt-1" type="password" formControlName="newSecret" maxlength="150" autocomplete="off"
            [placeholder]="current()?.secretSet ? 'Saved - leave empty to keep' : 'Not set'" [attr.aria-invalid]="invalid('newSecret')" />
        </label>
        <label>Till no<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" formControlName="shortcode" maxlength="50" autocomplete="off" required aria-required="true" [attr.aria-invalid]="invalid('shortcode')" />
        </label>
        <label>Head-office code<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" formControlName="hoCode" maxlength="50" autocomplete="off" required aria-required="true" [attr.aria-invalid]="invalid('hoCode')" />
        </label>
        <label>Portal initiator<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" formControlName="initiator" maxlength="50" autocomplete="off" required aria-required="true" [attr.aria-invalid]="invalid('initiator')" />
        </label>
        <label>Initiator password@if (!current()?.securitySet) {<span class="text-red-600" aria-hidden="true"> *</span>}
          <input class="mt-1" type="password" formControlName="newSecurity" maxlength="500" autocomplete="new-password"
            [placeholder]="current()?.securitySet ? 'Saved - leave empty to keep' : 'Not set'" [attr.aria-invalid]="invalid('newSecurity')" />
        </label>
        <label class="sm:col-span-2">Base URL
          <input class="mt-1" type="url" formControlName="baseUrl" maxlength="100" autocomplete="off"
            [placeholder]="current() ? 'Leave empty to keep the saved address' : 'Leave empty to use the default address'" [attr.aria-invalid]="invalid('baseUrl')" />
        </label>
        @if (submitted() && form.invalid) {
          <p class="field-error sm:col-span-2" role="alert">{{ missing() }}</p>
        }
        @if (error()) {
          <div role="alert" class="error-notice flex flex-wrap items-center gap-2 sm:col-span-2">
            <span class="min-w-0 flex-1 break-words">{{ error() }}</span>
            @if (conflict()) { <button type="button" class="secondary" [disabled]="busy()" (click)="reloadLatest()">Load latest values</button> }
          </div>
        }
      </form>
      <div dialog-actions>
        <button type="submit" form="mpesa-api-form" class="primary" [disabled]="busy() || conflict()">{{ busy() ? 'Saving…' : 'Save' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="cancel()">Cancel</button>
      </div>
    </app-dialog>`
})
export class MpesaApiDialogComponent {
  private readonly settings = inject(SettingsService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly mpesaApi = input<MpesaApiSettings | null>(null);
  readonly saved = output<MpesaApiSettings>();
  readonly closed = output<void>();
  readonly current = signal<MpesaApiSettings | null>(null);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly conflict = signal(false);
  readonly submitted = signal(false);

  readonly form = new FormGroup({
    newKey: new FormControl('', { nonNullable: true }), newSecret: new FormControl('', { nonNullable: true }),
    shortcode: new FormControl('', { nonNullable: true, validators: [Validators.required, notBlank] }),
    hoCode: new FormControl('', { nonNullable: true, validators: [Validators.required, notBlank] }),
    initiator: new FormControl('', { nonNullable: true, validators: [Validators.required, notBlank] }),
    newSecurity: new FormControl('', { nonNullable: true }),
    baseUrl: new FormControl('', { nonNullable: true, validators: [httpUrl] })
  });

  /** Desktop order of the required-field messages. */
  missing(): string {
    const c = this.form.controls;
    if (c.newKey.invalid) return 'Consumer key is required.';
    if (c.newSecret.invalid) return 'Consumer secret is required.';
    if (c.shortcode.invalid) return 'Till no is required.';
    if (c.hoCode.invalid) return 'Head-office code is required.';
    if (c.initiator.invalid) return 'Portal initiator is required.';
    if (c.newSecurity.invalid) return 'Initiator password is required.';
    return 'Base URL must be a full http(s) address, or empty.';
  }

  constructor() {
    effect(() => { if (this.open()) { const s = this.mpesaApi(); untracked(() => this.fill(s)); } });
  }

  invalid(name: keyof typeof this.form.controls): boolean {
    const control = this.form.controls[name];
    return control.invalid && (control.touched || this.submitted());
  }

  private fill(s: MpesaApiSettings | null): void {
    this.current.set(s); this.error.set(''); this.conflict.set(false); this.submitted.set(false);
    this.form.reset({ newKey: '', newSecret: '', newSecurity: '', shortcode: s?.shortcode ?? '', hoCode: s?.hoCode ?? '', initiator: s?.initiator ?? '', baseUrl: s?.baseUrl ?? '' });
    // A secret is required only while none is stored.
    const secret = (name: 'newKey' | 'newSecret' | 'newSecurity', stored: boolean | undefined) => {
      this.form.controls[name].setValidators(stored ? null : [Validators.required, notBlank]);
      this.form.controls[name].updateValueAndValidity({ emitEvent: false });
    };
    secret('newKey', s?.keySet); secret('newSecret', s?.secretSet); secret('newSecurity', s?.securitySet);
  }

  async save(): Promise<void> {
    if (this.busy() || this.conflict()) return;
    this.submitted.set(true); this.error.set('');
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const v = this.form.getRawValue();
    const input: MpesaApiSettingsInput = {
      shortcode: v.shortcode.trim(), hoCode: v.hoCode.trim(), initiator: v.initiator.trim(), baseUrl: v.baseUrl.trim(),
      newKey: v.newKey.trim() || null, newSecret: v.newSecret.trim() || null,
      newSecurity: v.newSecurity.trim() ? v.newSecurity : null // the password is kept exactly as typed, like the desktop
    };
    this.busy.set(true);
    try {
      const result = await this.settings.saveMpesaApi(this.current()?.version ?? null, input);
      this.saved.emit(result);
      this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.conflict.set(failure?.status === 409 && /changed since/i.test(failure.detail));
      this.error.set(failure?.detail || failure?.message || 'The M-Pesa API settings could not be saved. Please try again.');
    } finally { this.busy.set(false); }
  }

  async reloadLatest(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    try {
      const latest = await this.settings.mpesaApi();
      this.fill(latest);
      if (latest) this.saved.emit(latest);
      this.error.set('The latest saved values are shown. Enter your changes again, then save.');
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'The M-Pesa API settings could not be loaded.');
    } finally { this.busy.set(false); }
  }

  async cancel(): Promise<void> {
    if (this.busy()) return;
    if (this.form.dirty && !await this.dialogs.confirm('Discard changes?', 'Your unsaved settings will be lost.', 'Discard', 'Keep editing')) return;
    this.closed.emit();
  }
}
