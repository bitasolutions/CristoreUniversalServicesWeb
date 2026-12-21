import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { IconComponent } from '../../shared/icon.component';
import { GenerateTabComponent } from './generate-tab.component';
import { MonthlyTabComponent } from './monthly-tab.component';
import { RunsTabComponent } from './runs-tab.component';

type BillingSection = 'monthly' | 'generate' | 'runs';
const TITLES: Record<BillingSection, string> = { monthly: 'Month by month', generate: 'Generate a year', runs: 'Runs' };

/**
 * M13 Customers › Billing: one screen per section, chosen from the top menu's Billing submenu (owner, 21 Dec 2026: no tabs).
 * The route's data.section picks it; Billing › Payments is the payment entries page.
 */
@Component({
  selector: 'app-billing-page', imports: [IconComponent, MonthlyTabComponent, GenerateTabComponent, RunsTabComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-3 px-4 pt-3 pb-2">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold">
        <app-icon name="balance" class="h-6 w-6 text-blue-700" />Billing<span class="font-normal text-slate-400" aria-hidden="true">›</span>{{ title }}
      </h1>
    </header>
    @switch (section) {
      @case ('generate') { <app-billing-generate-tab /> }
      @case ('runs') { <app-billing-runs-tab /> }
      @default { <app-billing-monthly-tab /> }
    }
  `
})
export class BillingPageComponent {
  readonly section: BillingSection = inject(ActivatedRoute).snapshot.data['section'] ?? 'monthly';
  readonly title = TITLES[this.section] ?? TITLES.monthly;
}
