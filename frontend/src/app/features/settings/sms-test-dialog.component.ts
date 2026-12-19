import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, SmsTestResult } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { SettingsService } from './settings.service';

/** Desktop SmsSettings "Test SMS": sends "This is Test Message" to one number through the saved SMS API (a real, chargeable SMS). */
@Component({
  selector: 'app-sms-test-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" title="Send a test SMS"
      description="Sends &quot;This is Test Message&quot; through the saved SMS API. It is a real SMS and may be charged.">
      <form id="sms-test-form" (submit)="$event.preventDefault(); send()" class="grid gap-3" novalidate>
        <label>Mobile number<span class="text-red-600" aria-hidden="true"> *</span>
          <input class="mt-1" [formControl]="tel" inputmode="tel" maxlength="16" placeholder="0712345678" autocomplete="off" required aria-required="true"
            [attr.aria-invalid]="tel.invalid && submitted()" data-dialog-initial-focus />
        </label>
        @if (submitted() && tel.invalid) { <p class="field-error" role="alert">Enter a mobile number such as 0712345678 or 254712345678.</p> }
        @if (result(); as r) {
          <p role="status" class="rounded-md px-3 py-2 text-sm" [class]="r.sent ? 'bg-green-50 text-green-800' : 'error-notice'">
            {{ r.sent ? 'Sent to ' + r.mobile + '.' : 'Not sent to ' + r.mobile + '.' }} {{ r.description }}
          </p>
        }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        <button type="submit" form="sms-test-form" class="primary" [disabled]="busy()">{{ busy() ? 'Sending…' : 'Send' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
      </div>
    </app-dialog>`
})
export class SmsTestDialogComponent {
  private readonly settings = inject(SettingsService);
  readonly open = input(false);
  readonly closed = output<void>();
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly result = signal<SmsTestResult | null>(null);
  readonly tel = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.pattern(/^\s*(\+?254|0)?\s*[17][\d\s-]{8,10}$/)] });

  constructor() {
    effect(() => { if (this.open()) { this.submitted.set(false); this.error.set(''); this.result.set(null); } });
  }

  async send(): Promise<void> {
    if (this.busy()) return;
    this.submitted.set(true); this.error.set(''); this.result.set(null);
    if (this.tel.invalid) return;
    this.busy.set(true);
    try { this.result.set(await this.settings.sendTestSms(this.tel.value.trim())); }
    catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 429 ? 'Too many test messages. Wait a minute, then try again.' : failure?.detail || failure?.message || 'The test SMS could not be sent.');
    } finally { this.busy.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
