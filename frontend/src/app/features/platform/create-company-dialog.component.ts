import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { ApiError, PlatformTenant, ProvisionResult } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { addMonths, DEFAULT_CHARGE, DEFAULT_PERIOD_MONTHS, defaultEndsOn, todayEat } from '../../core/licence';
import { defaultDatabaseName, PlatformService, PROVISION_STEPS, PROVISIONING_OFF } from './platform.service';

type StepState = 'pending' | 'done' | 'failed';

/**
 * Platform › Companies › Create company (or Retry setup for a company whose setup stopped). One request runs every step on
 * the server; while it runs the steps show as in progress, and the answer marks each finished step and the one that failed.
 */
@Component({
  selector: 'app-create-company-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" [title]="retrying() ? 'Retry setup' : 'Create company'"
      [description]="retrying() ? 'Finish setting up ' + (retryOf()?.name ?? '') + '. Steps that already finished are skipped.' : 'Creates a new company database with all tables, then registers the company so people can sign in.'">
      <form id="create-company-form" (submit)="$event.preventDefault(); submit()" class="grid gap-3" novalidate>
        @if (!retrying()) {
          <label>Company code<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" [formControl]="code" maxlength="50" autocomplete="off" spellcheck="false" [readonly]="locked()" data-dialog-initial-focus
              (input)="codeChanged()" />
            <span class="mt-1 block text-xs text-slate-500">What people type to sign in. Lowercase letters, digits, - or _.</span>
          </label>
          <label>Company name<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" [formControl]="name" maxlength="150" autocomplete="off" [readonly]="locked()" />
          </label>
          <label>Database name<span class="text-red-600" aria-hidden="true"> *</span>
            <input class="mt-1" [formControl]="database" maxlength="100" autocomplete="off" spellcheck="false" [readonly]="locked()"
              (input)="databaseEdited.set(true)" />
            <span class="mt-1 block text-xs text-slate-500">A new database on this server. Letters, digits or _.</span>
          </label>
          <fieldset class="grid gap-3 rounded-md border border-slate-200 p-3 sm:grid-cols-3" [disabled]="locked()">
            <legend class="px-1 text-xs font-semibold text-slate-600">First licence</legend>
            <label>Charge (KES)<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" type="number" min="0.01" step="0.01" [formControl]="charge" />
            </label>
            <label>Period (months)<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" type="number" min="1" max="120" step="1" [formControl]="months" (input)="monthsChanged()" />
            </label>
            <label>Ends on<span class="text-red-600" aria-hidden="true"> *</span>
              <input class="mt-1" type="date" [formControl]="endsOn" (input)="endsOnEdited.set(true)" />
            </label>
            <span class="text-xs text-slate-500 sm:col-span-3">Starts as a 1-day licence at KES 1,500; change it if agreed. Each company pays its own amount. The end date is the last day it works; after that it is view only until you renew it.</span>
          </fieldset>
        }
        @if (busy()) {
          <p role="status" class="flex items-center gap-2 text-sm text-slate-700"><span class="step-spinner" aria-hidden="true"></span>Setting up {{ retrying() ? (retryOf()?.name ?? 'the company') : name.value.trim() }}… This usually takes a few seconds.</p>
        }
        @if (started()) {
          <ol class="grid gap-1 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm" aria-label="Setup steps">
            @for (s of steps(); track s.label) {
              <li class="flex items-center gap-2" [attr.data-state]="s.state">
                <span class="inline-flex h-4 w-4 items-center justify-center" aria-hidden="true">
                  @switch (s.state) {
                    @case ('done') { <span class="text-green-700">✓</span> }
                    @case ('failed') { <span class="text-red-700">✕</span> }
                    @default { <span class="text-slate-400">•</span> }
                  }
                </span>
                <span [class]="s.state === 'pending' ? 'text-slate-500' : s.state === 'failed' ? 'font-medium text-red-800' : 'text-slate-800'">{{ s.label }}</span>
              </li>
            }
          </ol>
        }
        @if (outcome(); as o) {
          @if (o.error) {
            <p role="alert" class="error-notice">Setup failed at {{ stepName(o.failedStep) }}: {{ o.error }}</p>
          } @else {
            <p role="status" class="rounded-md border border-green-200 bg-green-50 p-3 text-sm text-green-900">Created {{ o.tenant.name }}. Sign in with company code {{ o.tenant.code }} as peter.</p>
          }
        }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
      </form>
      <div dialog-actions>
        @if (outcome()?.error) {
          <button type="button" class="primary" [disabled]="busy()" (click)="retry()">Retry setup</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
        } @else if (outcome()) {
          <button type="button" class="primary" (click)="close()">Close</button>
        } @else {
          <button type="submit" form="create-company-form" class="primary" [disabled]="busy() || unavailable()">{{ busy() ? (retrying() ? 'Setting up…' : 'Creating…') : (retrying() ? 'Retry setup' : 'Create') }}</button>
          <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Cancel</button>
        }
      </div>
    </app-dialog>`
})
export class CreateCompanyDialogComponent {
  private readonly platform = inject(PlatformService);
  readonly open = input(false);
  /** Set to rerun setup for that company instead of creating a new one. */
  readonly retryOf = input<PlatformTenant | null>(null);
  readonly changed = output<void>();
  readonly closed = output<void>();
  readonly code = new FormControl('', { nonNullable: true });
  readonly name = new FormControl('', { nonNullable: true });
  readonly database = new FormControl('', { nonNullable: true });
  readonly charge = new FormControl<number | null>(null);
  readonly months = new FormControl<number | null>(1);
  readonly endsOn = new FormControl('', { nonNullable: true });
  readonly endsOnEdited = signal(false);
  readonly databaseEdited = signal(false);
  readonly busy = signal(false);
  readonly started = signal(false);
  readonly outcome = signal<ProvisionResult | null>(null);
  readonly error = signal('');
  readonly unavailable = signal(false);
  private readonly retryId = signal<string | null>(null);
  readonly retrying = computed(() => this.retryId() !== null);
  readonly locked = computed(() => this.busy() || this.outcome() !== null);
  readonly steps = computed<{ label: string; state: StepState }[]>(() => {
    const o = this.outcome();
    return PROVISION_STEPS.map(label => {
      if (o?.steps.includes(label)) return { label, state: 'done' as StepState };
      if (o?.failedStep === label) return { label, state: 'failed' as StepState };
      return { label, state: 'pending' as StepState };
    });
  });

  constructor() {
    effect(() => {
      if (!this.open()) return;
      const retry = this.retryOf();
      untracked(() => {
        this.code.setValue(''); this.name.setValue(''); this.database.setValue(''); this.databaseEdited.set(false);
        this.charge.setValue(DEFAULT_CHARGE); this.months.setValue(DEFAULT_PERIOD_MONTHS); this.endsOn.setValue(defaultEndsOn()); this.endsOnEdited.set(false);
        this.started.set(false); this.outcome.set(null); this.error.set(''); this.busy.set(false);
        this.retryId.set(retry?.id ?? null);
      });
    });
  }

  /** "Applying updates…" reads as "Applying updates" inside a sentence. */
  stepName(step: string | null): string { return (step ?? '').replace(/…$/, ''); }

  /** Until the end date is typed, it follows the period: today plus that many months. */
  monthsChanged(): void {
    const m = Number(this.months.value);
    if (!this.endsOnEdited() && Number.isInteger(m) && m >= 1 && m <= 120) this.endsOn.setValue(addMonths(todayEat(), m));
  }

  codeChanged(): void {
    if (!this.databaseEdited()) this.database.setValue(this.code.value.trim() ? defaultDatabaseName(this.code.value) : '');
  }

  async submit(): Promise<void> {
    if (this.busy()) return;
    if (this.retrying()) { await this.retry(); return; }
    this.error.set('');
    if (!this.code.value.trim() || !this.name.value.trim() || !this.database.value.trim()) { this.error.set('Enter the company code, company name and database name.'); return; }
    const charge = Number(this.charge.value), months = Number(this.months.value), endsOn = this.endsOn.value;
    if (!(charge > 0) || Math.round(charge * 100) !== charge * 100) { this.error.set('Licence charge must be more than zero, with at most two decimal places.'); return; }
    if (!Number.isInteger(months) || months < 1 || months > 120) { this.error.set('Licence period must be 1 to 120 months.'); return; }
    if (!/^\d{4}-\d{2}-\d{2}$/.test(endsOn)) { this.error.set('Choose the licence end date.'); return; }
    await this.run(() => this.platform.create({ code: this.code.value, name: this.name.value, databaseName: this.database.value,
      licenceEndsOn: endsOn, licenceCharge: charge, licencePeriodMonths: months }));
  }

  async retry(): Promise<void> {
    const id = this.retryId() ?? this.outcome()?.tenant.id;
    if (!id || this.busy()) return;
    this.retryId.set(id);
    await this.run(() => this.platform.retry(id));
  }

  private async run(call: () => Promise<ProvisionResult>): Promise<void> {
    this.busy.set(true); this.started.set(true); this.error.set(''); this.outcome.set(null);
    try {
      this.outcome.set(await call());
      this.changed.emit();
    } catch (e) {
      this.started.set(false);
      if (e instanceof ApiError && e.status === 503) { this.unavailable.set(true); this.error.set(PROVISIONING_OFF); }
      else this.error.set(e instanceof ApiError ? e.detail || e.message : 'The company could not be created. Please try again.');
    } finally { this.busy.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
