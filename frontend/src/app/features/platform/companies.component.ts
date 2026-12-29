import { Component, inject, OnInit, signal } from '@angular/core';
import { ApiError, PlatformTenant } from '../../api';
import { IconComponent } from '../../shared/icon.component';
import { CreateCompanyDialogComponent } from './create-company-dialog.component';
import { LicenceDialogComponent } from './licence-dialog.component';
import { formatDay, licenceState, STATE_CLASS, STATE_LABEL } from '../../core/licence';
import { PlatformService } from './platform.service';

const EAT = new Intl.DateTimeFormat('en-GB', { timeZone: 'Africa/Nairobi', day: '2-digit', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', hour12: false });

/** Platform › Companies (peter only): every company in the master registry, Create company, and Retry setup for unfinished ones. */
@Component({
  selector: 'app-companies', imports: [IconComponent, CreateCompanyDialogComponent, LicenceDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="estates" class="h-6 w-6 text-blue-700" />Companies</h1>
      <div class="ml-auto flex flex-wrap items-center justify-end gap-2">
        <button type="button" class="secondary" [disabled]="loading()" (click)="reload()">Refresh</button>
        <button type="button" class="primary" (click)="openCreate(null)">Create company</button>
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white">
      <p class="shrink-0 border-b border-slate-200 px-3 py-2 text-xs text-slate-600">Each company has its own database and its own licence. Only you can see this screen. An expired company is view only until you renew it.</p>
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Companies table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && !tenants().length) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading…</p>
        } @else {
          <table class="w-full min-w-[1040px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Code</th><th scope="col" class="px-3 py-2">Name</th><th scope="col" class="px-3 py-2">Database</th>
                <th scope="col" class="px-3 py-2">Status</th><th scope="col" class="px-3 py-2">Licence</th><th scope="col" class="px-3 py-2">Ends on</th>
                <th scope="col" class="px-3 py-2 text-right">Charge (KES)</th><th scope="col" class="px-3 py-2">Period</th><th scope="col" class="px-3 py-2">Created (EAT)</th><th scope="col" class="px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (t of tenants(); track t.id) {
                <tr class="border-t border-slate-200">
                  <td class="px-3 py-2 font-mono">{{ t.code }}</td>
                  <td class="px-3 py-2">{{ t.name }}</td>
                  <td class="px-3 py-2 font-mono text-slate-700">{{ t.databaseName }}</td>
                  <td class="px-3 py-2">
                    @if (t.ready) { <span class="rounded bg-green-100 px-2 py-0.5 text-xs font-medium text-green-800">Ready</span> }
                    @else { <span class="rounded bg-amber-100 px-2 py-0.5 text-xs font-medium text-amber-900">Setup failed</span> }
                  </td>
                  <td class="px-3 py-2"><span class="rounded px-2 py-0.5 text-xs font-medium whitespace-nowrap" [class]="stateClass(t)">{{ stateLabel(t) }}</span></td>
                  <td class="px-3 py-2 whitespace-nowrap">{{ day(t.licenceEndsOn) || '—' }}</td>
                  <td class="px-3 py-2 text-right">{{ t.licenceCharge === null ? '—' : money(t.licenceCharge) }}</td>
                  <td class="px-3 py-2 whitespace-nowrap">{{ t.licencePeriodMonths ? t.licencePeriodMonths + ' month' + (t.licencePeriodMonths === 1 ? '' : 's') : '—' }}</td>
                  <td class="px-3 py-2 whitespace-nowrap">{{ created(t) }}</td>
                  <td class="px-3 py-2 text-right whitespace-nowrap">
                    @if (!t.ready) { <button type="button" class="secondary" (click)="openCreate(t)">Retry setup</button> }
                    @else { <button type="button" class="secondary" [attr.aria-label]="'Licence for ' + t.name" (click)="openLicence(t)">Licence</button> }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-create-company-dialog [open]="dialogOpen()" [retryOf]="retryOf()" (changed)="reload()" (closed)="dialogOpen.set(false)" />
    <app-licence-dialog [open]="licenceOpen()" [tenant]="licenceFor()" (changed)="reload()" (closed)="licenceOpen.set(false)" />`
})
export class CompaniesComponent implements OnInit {
  private readonly platform = inject(PlatformService);
  readonly tenants = signal<PlatformTenant[]>([]);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly dialogOpen = signal(false);
  readonly retryOf = signal<PlatformTenant | null>(null);
  readonly licenceOpen = signal(false);
  readonly licenceFor = signal<PlatformTenant | null>(null);
  readonly day = formatDay;

  ngOnInit(): void { void this.reload(); }

  async reload(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try { this.tenants.set(await this.platform.list()); }
    catch (e) { this.error.set(e instanceof ApiError ? e.message : 'The companies could not be loaded.'); }
    finally { this.loading.set(false); }
  }

  openCreate(t: PlatformTenant | null): void { this.retryOf.set(t); this.dialogOpen.set(true); }
  openLicence(t: PlatformTenant): void { this.licenceFor.set(t); this.licenceOpen.set(true); }
  stateLabel(t: PlatformTenant): string { return STATE_LABEL[licenceState(t.licenceEndsOn)]; }
  stateClass(t: PlatformTenant): string { return STATE_CLASS[licenceState(t.licenceEndsOn)]; }
  money(v: number): string { return v.toLocaleString('en-KE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }

  /** The registry stores UTC; shown in EAT as dd MMM yyyy HH:mm. */
  created(t: PlatformTenant): string {
    const utc = /[zZ]|[+-]\d\d:\d\d$/.test(t.createdUtc) ? t.createdUtc : t.createdUtc + 'Z';
    const parts = Object.fromEntries(EAT.formatToParts(new Date(utc)).map(p => [p.type, p.value]));
    return `${parts['day']} ${parts['month']} ${parts['year']} ${parts['hour']}:${parts['minute']}`;
  }
}
