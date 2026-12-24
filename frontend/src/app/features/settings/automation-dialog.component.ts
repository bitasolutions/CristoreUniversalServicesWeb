import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, AutomationSettings } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { AutomationService } from '../automation/automation.service';

/** M21 company letter (K for K1, K2...), Require ID number, and giving existing customers system account numbers. */
@Component({
  selector: 'app-automation-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" title="Customer numbers"
      description="System account numbers are the company letter followed by a running number, for example K1, K2, K3. They are never reused.">
      <form id="automation-form" (submit)="$event.preventDefault(); save()" class="grid gap-3" novalidate>
        <label>Company letter
          <input class="mt-1 uppercase" [formControl]="prefix" maxlength="5" placeholder="K" autocomplete="off" data-dialog-initial-focus
            [attr.aria-invalid]="prefix.invalid && submitted()" aria-describedby="prefix-help" />
        </label>
        <p id="prefix-help" class="-mt-2 text-xs text-slate-500">
          @if (settings()?.prefixLocked) { Locked — numbers already issued. } @else { 1 to 5 letters A to Z. It cannot change once numbers are issued. }
        </p>
        @if (submitted() && prefix.invalid) { <p class="field-error" role="alert">Use 1 to 5 letters A to Z.</p> }
        <label class="flex items-center gap-2"><input type="checkbox" class="h-4 w-4" [formControl]="requireIdNo" /> Require an ID number for every customer</label>
        @if (settings(); as s) {
          <div class="rounded-md border border-slate-200 bg-slate-50 p-3 text-sm">
            <p>Next number: <strong>{{ s.accountPrefix ? s.accountPrefix + s.nextNumber : 'set a company letter first' }}</strong></p>
            <p>Customers without a number: <strong>{{ s.customersWithoutNumber }}</strong></p>
            @if (canWrite()) {
              <button type="button" class="primary mt-2" [disabled]="busy() || !s.accountPrefix || s.customersWithoutNumber === 0 || dirty()"
                [attr.title]="dirty() ? 'Save the company letter first' : null" (click)="assign()">Assign system account numbers</button>
            }
          </div>
        }
        @if (notice()) { <p role="status" class="rounded-md bg-green-50 px-3 py-2 text-sm text-green-800">{{ notice() }}</p> }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        @if (canWrite()) { <button type="submit" form="automation-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save' }}</button> }
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
      </div>
    </app-dialog>`
})
export class AutomationDialogComponent {
  private readonly automation = inject(AutomationService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly canWrite = input(false);
  readonly closed = output<void>();
  readonly changed = output<AutomationSettings>();
  readonly settings = signal<AutomationSettings | null>(null);
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly notice = signal('');
  readonly prefix = new FormControl('', { nonNullable: true, validators: [Validators.pattern(/^\s*[A-Za-z]{1,5}\s*$/)] });
  readonly requireIdNo = new FormControl(false, { nonNullable: true });

  constructor() {
    effect(() => { if (this.open()) void this.load(); });
  }

  dirty(): boolean {
    const s = this.settings();
    return !!s && (this.prefix.value.trim().toUpperCase() || null) !== (s.accountPrefix ?? null);
  }

  private apply(s: AutomationSettings): void {
    this.settings.set(s);
    this.prefix.setValue(s.accountPrefix ?? '');
    this.requireIdNo.setValue(s.requireIdNo);
    if (s.prefixLocked || !this.canWrite()) this.prefix.disable(); else this.prefix.enable();
    if (this.canWrite()) this.requireIdNo.enable(); else this.requireIdNo.disable();
    this.changed.emit(s);
  }

  private async load(): Promise<void> {
    this.submitted.set(false); this.error.set(''); this.notice.set(''); this.settings.set(null); this.busy.set(true);
    try { this.apply(await this.automation.settings()); }
    catch (error) { this.error.set(this.message(error, 'The automation settings could not be loaded.')); }
    finally { this.busy.set(false); }
  }

  async save(): Promise<void> {
    const s = this.settings();
    if (this.busy() || !s || !this.canWrite()) return;
    this.submitted.set(true); this.error.set(''); this.notice.set('');
    if (this.prefix.invalid) return;
    this.busy.set(true);
    try {
      this.apply(await this.automation.save(s.version, { accountPrefix: this.prefix.value.trim().toUpperCase() || null, requireIdNo: this.requireIdNo.value }));
      this.notice.set('Saved.');
    } catch (error) { this.error.set(this.message(error, 'The settings could not be saved.')); }
    finally { this.busy.set(false); }
  }

  async assign(): Promise<void> {
    const s = this.settings();
    if (this.busy() || !s?.accountPrefix) return;
    const n = s.customersWithoutNumber;
    if (!await this.dialogs.confirm('Assign system account numbers',
      `Give ${n} customer${n === 1 ? '' : 's'} numbers from ${s.accountPrefix}${s.nextNumber}, oldest customer first? Numbers cannot be taken back.`, 'Assign', 'Cancel')) return;
    this.busy.set(true); this.error.set(''); this.notice.set('');
    try {
      const r = await this.automation.assignNumbers();
      this.apply(r.settings);
      this.notice.set(r.assigned === 0 ? 'Every customer already has a number.' : `Assigned ${r.first}–${r.last} (${r.assigned} customer${r.assigned === 1 ? '' : 's'}).`);
    } catch (error) { this.error.set(this.message(error, 'Numbers could not be assigned.')); }
    finally { this.busy.set(false); }
  }

  private message(error: unknown, fallback: string): string {
    const e = error instanceof ApiError ? error : null;
    return e?.status === 409 ? 'These settings were changed since you opened them. Close and open again.' : e?.detail || e?.message || fallback;
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
