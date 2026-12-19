import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { IconComponent, IconName } from '../../shared/icon.component';
import { ExpensesTabComponent } from './expenses-tab.component';
import { PayablesTabComponent } from './payables-tab.component';
import { ReceivablesTabComponent } from './receivables-tab.component';
import { SetupTabComponent } from './setup-tab.component';

export type AccountsView = 'expenses' | 'types' | 'services' | 'suppliers' | 'payables' | 'receivables';
const HEADINGS: Record<AccountsView, { title: string; icon: IconName }> = {
  expenses: { title: 'Expenses', icon: 'charges' },
  types: { title: 'Expense types', icon: 'charges' },
  services: { title: 'Services', icon: 'charges' },
  suppliers: { title: 'Suppliers', icon: 'supplier' },
  payables: { title: 'Payables', icon: 'supplier' },
  receivables: { title: 'Receivables', icon: 'customers' }
};

/**
 * M11 screens, one per top-menu item (owner, 19 Dec 2026): Accounts menu (Expenses, Expense types, Services),
 * Suppliers menu (Suppliers, Payables) and Customers menu (Receivables). The route's data.view picks the screen.
 */
@Component({
  selector: 'app-accounts', imports: [IconComponent, ExpensesTabComponent, PayablesTabComponent, ReceivablesTabComponent, SetupTabComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 items-center gap-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon [name]="heading.icon" class="h-6 w-6 text-blue-700" />{{ heading.title }}</h1>
    </header>
    @switch (view) {
      @case ('expenses') { <app-expenses-tab /> }
      @case ('types') { <app-setup-tab kind="type" /> }
      @case ('services') { <app-setup-tab kind="service" /> }
      @case ('suppliers') { <app-setup-tab kind="supplier" /> }
      @case ('payables') { <app-payables-tab /> }
      @case ('receivables') { <app-receivables-tab /> }
    }
  `
})
export class AccountsComponent {
  readonly view = inject(ActivatedRoute).snapshot.data['view'] as AccountsView;
  readonly heading = HEADINGS[this.view];
}
