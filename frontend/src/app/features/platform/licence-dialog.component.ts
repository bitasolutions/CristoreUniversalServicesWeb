import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ApiError, LicenceHistory, PlatformTenant } from '../../api';
import { dayOf, DEFAULT_CHARGE, DEFAULT_PERIOD_MONTHS, extend, formatDay, licenceState, STATE_CLASS, STATE_LABEL } from '../../core/licence';
import { DialogComponent } from '../../shared/dialog.component';
import { PlatformService } from './platform.service';

/**
 * Owner 29 Dec 2026: Platform › Companies › Licence (peter only). Each company has its own charge and period (no packages).
 * Saving sets the new end date (the last usable day) at once: an expired company can make changes again straight away.
 */
@Component({
  selector: 'app-licence-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" [title]="'Licence · ' + (tenant()?.name ?? '')"
      description="Set when this company's licence ends, what it pays and how often. Saving takes effect at once.">
      <form id="licence-form" (submit)="$event.preventDefault(); save()" class="grid gap-3" novalidate>
        <p class="flex flex-wrap items-center gap-2 text-sm">
          <span class="rounded px-2 py-0.5 text-xs font-medium" [class]="stateClass()">{{ stateLabel() }}</span>
          @if (tenant()?.licenceEndsOn) { <span>Current end date: <strong>{{ day(tenant()?.licenceEndsOn) }}</strong></span> }
          @else { <span class="text-slate-600">No licence set yet — the company works without limits until you set one.</span> }
        </p>
        <div class="grid gap-3 sm:grid-cols-2">
          <label>Charge per period (KES)<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" type="number" min="0.01" step="0.01" [formControl]="charge" data-dialog-initial-focus />
          </label>
          <label>Period (months)<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" type="number" min="1" max="120" step="1" [formControl]="months" />
          </label>
        </div>
        <div class="flex flex-wrap items-end gap-2">
          <label class="min-w-[12rem] flex-1">New end date (last day it works)<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" type="date" [formControl]="endsOn" />
          </label>
          <button type="button" class="secondary" [disabled]="busy()" (click)="extendOnce()">Extend by one period</button>
        </div>
        <label>Note
          <input class="mt-1" [formControl]="note" maxlength="200" autocomplete="off" placeholder="e.g. Paid Jan–Mar by M-Pesa" />
        </label>
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
        <section aria-label="Licence history" class="rounded-md border border-slate-200">
          <h3 class="border-b border-slate-200 bg-slate-50 px-3 py-1.5 text-xs font-semibold text-slate-600">History</h3>
          <div class="max-h-48 overflow-auto overscroll-contain">
            @if (history().length) {
              <table class="w-full text-xs">
                <thead class="sticky top-0 bg-white text-left text-slate-500">
                  <tr><th class="px-3 py-1">Recorded (EAT)</th><th class="px-3 py-1">End date</th><th class="px-3 py-1 text-right">Charge</th><th class="px-3 py-1">Period</th><th class="px-3 py-1">Note</th></tr>
                </thead>
                <tbody>
                  @for (h of history(); track $index) {
                    <tr class="border-t border-slate-100">
                      <td class="px-3 py-1 whitespace-nowrap">{{ recorded(h) }}</td>
                      <td class="px-3 py-1 whitespace-nowrap">{{ h.oldEndsOn ? day(h.oldEndsOn) + ' → ' : '' }}{{ day(h.newEndsOn) }}</td>
                      <td class="px-3 py-1 text-right">{{ money(h.charge) }}</td>
                      <td class="px-3 py-1 whitespace-nowrap">{{ h.periodMonths }} mo</td>
                      <td class="px-3 py-1">{{ h.note }}</td>
                    </tr>
                  }
                </tbody>
              </table>
            } @else { <p class="px-3 py-2 text-xs text-slate-500">{{ historyLoading() ? 'Loading…' : 'No changes yet.' }}</p> }
          </div>
        </section>
      </form>
      <div dialog-actions>
        <button type="submit" form="licence-form" class="primary" [disabled]="busy()">{{ busy() ? 'Saving…' : 'Save licence' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Cancel</button>
      </div>
    </app-dialog>`
})
export class LicenceDialogComponent {
  private readonly platform = inject(PlatformService);
  readonly open = input(false);
  readonly tenant = input<PlatformTenant | null>(null);
  readonly changed = output<void>();
  readonly closed = output<void>();
  readonly charge = new FormControl<number | null>(null);
  readonly months = new FormControl<number | null>(1);
  readonly endsOn = new FormControl('', { nonNullable: true });
  readonly note = new FormControl('', { nonNullable: true });
  readonly busy = signal(false);
  readonly error = signal('');
  readonly history = signal<LicenceHistory[]>([]);
  readonly historyLoading = signal(false);
  private readonly state = computed(() => licenceState(this.tenant()?.licenceEndsOn ?? null));
  readonly stateLabel = computed(() => STATE_LABEL[this.state()]);
  readonly stateClass = computed(() => STATE_CLASS[this.state()]);
  readonly day = formatDay;

  constructor() {
    effect(() => {
      if (!this.open()) return;
      const t = this.tenant();
      untracked(() => {
        this.error.set(''); this.busy.set(false); this.note.setValue(''); this.history.set([]);
        this.charge.setValue(t?.licenceCharge ?? DEFAULT_CHARGE);
        this.months.setValue(t?.licencePeriodMonths ?? DEFAULT_PERIOD_MONTHS);
        this.endsOn.setValue(extend(t?.licenceEndsOn ?? null, t?.licencePeriodMonths ?? 1));
        if (t) void this.loadHistory(t.id);
      });
    });
  }

  private async loadHistory(id: string): Promise<void> {
    this.historyLoading.set(true);
    try { const h = await this.platform.history(id); if (this.tenant()?.id === id) this.history.set(h); }
    catch { /* the dialog still works without the history */ }
    finally { this.historyLoading.set(false); }
  }

  extendOnce(): void {
    const months = Number(this.months.value);
    if (!Number.isInteger(months) || months < 1 || months > 120) { this.error.set('Period must be 1 to 120 months.'); return; }
    this.error.set('');
    this.endsOn.setValue(extend(this.tenant()?.licenceEndsOn ?? null, months));
  }

  async save(): Promise<void> {
    const t = this.tenant(); if (!t || this.busy()) return;
    const charge = Number(this.charge.value), months = Number(this.months.value), endsOn = dayOf(this.endsOn.value);
    if (!(charge > 0) || Math.round(charge * 100) !== charge * 100) { this.error.set('Charge must be more than zero, with at most two decimal places.'); return; }
    if (!Number.isInteger(months) || months < 1 || months > 120) { this.error.set('Period must be 1 to 120 months.'); return; }
    if (!/^\d{4}-\d{2}-\d{2}$/.test(endsOn)) { this.error.set('Choose the new end date.'); return; }
    this.busy.set(true); this.error.set('');
    try {
      await this.platform.renew(t.id, { endsOn, charge, periodMonths: months, note: this.note.value.trim() || null });
      this.changed.emit();
      this.busy.set(false);
      this.closed.emit();
    } catch (e) {
      this.error.set(e instanceof ApiError ? e.detail || e.message : 'The licence could not be saved. Please try again.');
      this.busy.set(false);
    }
  }

  money(v: number): string { return v.toLocaleString('en-KE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }

  recorded(h: LicenceHistory): string {
    const utc = /[zZ]|[+-]\d\d:\d\d$/.test(h.recordedUtc) ? h.recordedUtc : h.recordedUtc + 'Z';
    return new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Nairobi', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false }).format(new Date(utc));
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
