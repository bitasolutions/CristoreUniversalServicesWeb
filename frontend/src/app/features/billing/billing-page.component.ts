import { Component, signal } from '@angular/core';
import { IconComponent } from '../../shared/icon.component';
import { GenerateTabComponent } from './generate-tab.component';
import { RegularPaymentsTabComponent } from './regular-payments-tab.component';
import { RunsTabComponent } from './runs-tab.component';

type BillingTab = 'generate' | 'runs' | 'payments';

/** M13 Customers › Billing: generate a year for regular customers, the run log, and regular-customer payments. */
@Component({
  selector: 'app-billing-page', imports: [IconComponent, GenerateTabComponent, RunsTabComponent, RegularPaymentsTabComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-3 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="balance" class="h-6 w-6 text-blue-700" />Billing</h1>
      <nav class="flex gap-1 rounded-md border border-slate-300 bg-white p-0.5 text-sm" aria-label="Billing sections">
        @for (t of tabs; track t.id) {
          <button type="button" class="rounded px-3 py-1" [class.bg-blue-700]="tab() === t.id" [class.text-white]="tab() === t.id"
            [attr.aria-current]="tab() === t.id ? 'page' : null" (click)="tab.set(t.id)">{{ t.label }}</button>
        }
      </nav>
    </header>
    @switch (tab()) {
      @case ('generate') { <app-billing-generate-tab /> }
      @case ('runs') { <app-billing-runs-tab /> }
      @case ('payments') { <app-regular-payments-tab /> }
    }
  `
})
export class BillingPageComponent {
  readonly tabs: { id: BillingTab; label: string }[] = [{ id: 'generate', label: 'Generate' }, { id: 'runs', label: 'Runs' }, { id: 'payments', label: 'Payments' }];
  readonly tab = signal<BillingTab>('generate');
}
