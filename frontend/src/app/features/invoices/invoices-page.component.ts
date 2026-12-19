import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { IconComponent } from '../../shared/icon.component';
import { InvoicesTabComponent } from './invoices-tab.component';
import { PaymentsTabComponent } from './payments-tab.component';
import { InvoiceReceivablesTabComponent } from './receivables-tab.component';

export type InvoicesView = 'invoices' | 'payments' | 'receivables';
const HEADINGS: Record<InvoicesView, string> = { invoices: 'Invoices', payments: 'Payments received', receivables: 'Receivables' };

/** M12 Customers menu screens: Invoices, Payments received and Receivables (invoice balances). The route's data.view picks the screen. */
@Component({
  selector: 'app-invoices-page', imports: [IconComponent, InvoicesTabComponent, PaymentsTabComponent, InvoiceReceivablesTabComponent],
  host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 items-center gap-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="customers" class="h-6 w-6 text-blue-700" />{{ heading }}</h1>
    </header>
    @switch (view) {
      @case ('invoices') { <app-invoices-tab /> }
      @case ('payments') { <app-payments-tab /> }
      @case ('receivables') { <app-invoice-receivables-tab /> }
    }
  `
})
export class InvoicesPageComponent {
  readonly view = inject(ActivatedRoute).snapshot.data['view'] as InvoicesView;
  readonly heading = HEADINGS[this.view];
}
