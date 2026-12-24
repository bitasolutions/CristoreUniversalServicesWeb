import { Component, Injector, afterNextRender, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, PaymentLinkSettings, PaymentLinksCreated } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { AutomationService } from '../automation/automation.service';

/**
 * M22 payment links: Paybill / Buy Goods, till number, M-Pesa pull, the Equity Bank login, and generating the company's links.
 * New links are shown once (the server keeps only a hash) and stop the old ones at once.
 */
@Component({
  selector: 'app-payment-links-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" title="Payment links"
      description="Safaricom and the banks send payments to these links. Each company has its own; payments arrive on the M-Pesa screen by themselves.">
      <form id="payment-links-form" (submit)="$event.preventDefault(); save()" class="grid gap-3" novalidate>
        <fieldset class="grid gap-1">
          <legend class="text-sm font-medium">How customers pay</legend>
          <label class="flex items-center gap-2"><input type="radio" class="h-4 w-4" [formControl]="mode" value="paybill" data-dialog-initial-focus /> Paybill (customers type an account number)</label>
          <label class="flex items-center gap-2"><input type="radio" class="h-4 w-4" [formControl]="mode" value="buygoods" /> Buy Goods (till number)</label>
        </fieldset>
        @if (mode.value === 'buygoods') {
          <label>Till number
            <input class="mt-1" [formControl]="till" inputmode="numeric" maxlength="10" autocomplete="off" [attr.aria-invalid]="till.invalid && submitted()" />
          </label>
          @if (submitted() && till.invalid) { <p class="field-error" role="alert">Enter 5 to 10 digits.</p> }
        }
        <label class="flex items-center gap-2"><input type="checkbox" class="h-4 w-4" [formControl]="pull" /> Also ask Safaricom every 5 minutes for payments that did not arrive (pull)</label>
        <div>
          <label class="flex items-center gap-2"><input type="checkbox" class="h-4 w-4" [formControl]="autoMatch" /> Match received payments automatically</label>
          <p class="mt-1 text-xs text-slate-500">Only when exactly one customer matches; it pays the first unpaid month of this year. Others stay on M-Pesa › Payments for manual matching.</p>
        </div>

        <fieldset class="grid gap-2 rounded-md border border-slate-200 p-3">
          <legend class="px-1 text-sm font-medium">Equity Bank (optional)</legend>
          <label>Username <input class="mt-1" [formControl]="equityUser" maxlength="60" autocomplete="off" /></label>
          <label>Password
            <input class="mt-1" type="password" [formControl]="equityPassword" maxlength="200" autocomplete="new-password"
              [placeholder]="settings()?.equityPasswordSet ? 'Saved — leave blank to keep' : ''" [attr.aria-invalid]="equityPassword.invalid && submitted()" />
          </label>
          @if (submitted() && equityPassword.invalid) { <p class="field-error" role="alert">Use at least 8 characters.</p> }
          <label>Biller code <input class="mt-1" [formControl]="equityBiller" inputmode="numeric" maxlength="20" autocomplete="off" /></label>
          <p class="text-xs text-slate-500">Leave the username blank to remove the Equity login. Give Equity the same username and password.</p>
        </fieldset>

        <div class="rounded-md border border-slate-200 bg-slate-50 p-3 text-sm">
          <p>Links: <strong>{{ settings()?.linkSet ? 'generated' : 'not generated yet' }}</strong></p>
          @if (canGenerate()) {
            <button type="button" class="secondary mt-2" [disabled]="busy() || !settings()" (click)="newLinks()">New links</button>
          } @else if (canWrite()) {
            <p class="mt-1 text-xs text-slate-500">Only an Admin can generate new links.</p>
          }
          @if (links(); as l) {
            <p id="payment-links-shown" class="mt-3 scroll-mt-2 font-medium text-amber-800">Shown once. Register these with Safaricom and the bank now.</p>
            <dl class="mt-2 grid gap-2">
              @for (row of rows(l); track row.label) {
                <div>
                  <dt class="text-xs text-slate-500">{{ row.label }}</dt>
                  <dd class="flex items-center gap-2">
                    <input class="min-w-0 flex-1 font-mono text-xs" [value]="row.url" readonly [attr.aria-label]="row.label" />
                    <button type="button" class="secondary shrink-0" (click)="copy(row.url, row.label)">Copy</button>
                  </dd>
                </div>
              }
            </dl>
          }
        </div>
        @if (notice()) { <p role="status" class="rounded-md bg-green-50 px-3 py-2 text-sm text-green-800">{{ notice() }}</p> }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        @if (canWrite()) { <button type="submit" form="payment-links-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save' }}</button> }
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
      </div>
    </app-dialog>`
})
export class PaymentLinksDialogComponent {
  private readonly automation = inject(AutomationService);
  private readonly dialogs = inject(DialogService);
  private readonly injector = inject(Injector);
  readonly open = input(false);
  readonly canWrite = input(false);
  /** Spec: only an Admin generates links (it stops the registered ones and shows the secret). */
  readonly canGenerate = input(false);
  readonly closed = output<void>();
  readonly changed = output<PaymentLinkSettings>();
  readonly settings = signal<PaymentLinkSettings | null>(null);
  readonly links = signal<PaymentLinksCreated | null>(null);
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly mode = new FormControl<'paybill' | 'buygoods'>('paybill', { nonNullable: true });
  readonly till = new FormControl('', { nonNullable: true, validators: [Validators.pattern(/^\s*(\d{5,10})?\s*$/)] });
  readonly pull = new FormControl(false, { nonNullable: true });
  readonly autoMatch = new FormControl(false, { nonNullable: true });
  readonly equityUser = new FormControl('', { nonNullable: true });
  readonly equityPassword = new FormControl('', { nonNullable: true, validators: [Validators.pattern(/^$|^.{8,}$/)] });
  readonly equityBiller = new FormControl('', { nonNullable: true });
  private readonly controls = [this.mode, this.till, this.pull, this.autoMatch, this.equityUser, this.equityPassword, this.equityBiller];

  constructor() {
    effect(() => { if (this.open()) void this.load(); });
  }

  rows(l: PaymentLinksCreated): { label: string; url: string }[] {
    return [
      { label: 'M-Pesa confirmation URL', url: l.c2bConfirm }, { label: 'M-Pesa validation URL', url: l.c2bValidate },
      { label: 'Family Bank notification URL', url: l.familyNotify }, { label: 'Equity Bank base URL', url: l.equityBase }
    ];
  }

  private apply(s: PaymentLinkSettings): void {
    this.settings.set(s);
    this.mode.setValue(s.isPaybill ? 'paybill' : 'buygoods');
    this.till.setValue(s.tillNumber ?? '');
    this.pull.setValue(s.pullEnabled);
    this.autoMatch.setValue(s.autoMatch);
    this.equityUser.setValue(s.equityUsername ?? '');
    this.equityPassword.setValue('');
    this.equityBiller.setValue(s.equityBillerCode ?? '');
    for (const c of this.controls) if (this.canWrite()) c.enable(); else c.disable();
    this.changed.emit(s);
  }

  private async load(): Promise<void> {
    this.submitted.set(false); this.error.set(''); this.notice.set(''); this.links.set(null); this.settings.set(null); this.busy.set(true);
    try { this.apply(await this.automation.paymentLinks()); }
    catch (error) { this.error.set(this.message(error, 'The payment link settings could not be loaded.')); }
    finally { this.busy.set(false); }
  }

  async save(): Promise<void> {
    const s = this.settings();
    if (this.busy() || !s || !this.canWrite()) return;
    this.submitted.set(true); this.error.set(''); this.notice.set('');
    if (this.till.invalid || this.equityPassword.invalid) return;
    this.busy.set(true);
    try {
      this.apply(await this.automation.savePaymentLinks({
        version: s.version, isPaybill: this.mode.value === 'paybill', tillNumber: this.till.value.trim() || null, pullEnabled: this.pull.value,
        equityUsername: this.equityUser.value.trim() || null, newEquityPassword: this.equityPassword.value || null,
        equityBillerCode: this.equityBiller.value.trim() || null, autoMatch: this.autoMatch.value
      }));
      this.notice.set('Saved.');
    } catch (error) { this.error.set(this.message(error, 'The settings could not be saved.')); }
    finally { this.busy.set(false); }
  }

  async newLinks(): Promise<void> {
    if (this.busy()) return;
    if (this.settings()?.linkSet && !await this.dialogs.confirm('New links',
      'Links already registered with Safaricom or the bank will stop working. Generate new links?', 'Generate', 'Cancel')) return;
    this.busy.set(true); this.error.set(''); this.notice.set('');
    try {
      this.links.set(await this.automation.newPaymentLinks());
      // Shown once: bring the new links into view inside the dialog body.
      afterNextRender(() => document.getElementById('payment-links-shown')?.scrollIntoView({ block: 'start' }), { injector: this.injector });
      const s = await this.automation.paymentLinks();
      this.settings.set(s); this.changed.emit(s);
    } catch (error) { this.error.set(this.message(error, 'New links could not be generated.')); }
    finally { this.busy.set(false); }
  }

  async copy(url: string, label: string): Promise<void> {
    try { await navigator.clipboard.writeText(url); this.notice.set(`${label} copied.`); }
    catch { this.error.set('Copy is not available here. Select the link and copy it.'); }
  }

  private message(error: unknown, fallback: string): string {
    const e = error instanceof ApiError ? error : null;
    return e?.status === 409 ? 'These settings were changed since you opened them. Close and open again.' : e?.detail || e?.message || fallback;
  }

  close(): void { if (!this.busy()) { this.links.set(null); this.closed.emit(); } }
}
