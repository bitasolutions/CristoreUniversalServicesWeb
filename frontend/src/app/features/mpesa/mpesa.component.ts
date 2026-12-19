import { Component, signal } from '@angular/core';
import { IconComponent } from '../../shared/icon.component';
import { MpesaMessagesComponent } from './mpesa-messages.component';
import { MpesaPaymentsComponent } from './mpesa-payments.component';

/** M09 M-Pesa screen: Payments (desktop ProcessedMpesa) and Raw messages (desktop MpesaFullMessages) tabs. */
@Component({
  selector: 'app-mpesa', imports: [IconComponent, MpesaPaymentsComponent, MpesaMessagesComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="mpesa" class="h-6 w-6 text-blue-700" />M-Pesa</h1>
      <div role="tablist" aria-label="M-Pesa views" class="flex gap-1 rounded-md bg-slate-100 p-1">
        @for (t of tabs; track t.id) {
          <button type="button" role="tab" [id]="'mpesa-tab-' + t.id" [attr.aria-selected]="tab() === t.id" [attr.aria-controls]="'mpesa-panel-' + t.id"
            class="rounded px-3 py-1 text-sm" [class]="tab() === t.id ? 'bg-white font-semibold text-blue-700 shadow-sm' : 'text-slate-600 hover:text-slate-900'"
            (click)="tab.set(t.id)">{{ t.label }}</button>
        }
      </div>
    </header>
    @if (tab() === 'payments') {
      <app-mpesa-payments role="tabpanel" id="mpesa-panel-payments" aria-labelledby="mpesa-tab-payments" />
    } @else {
      <app-mpesa-messages role="tabpanel" id="mpesa-panel-messages" aria-labelledby="mpesa-tab-messages" />
    }
  `
})
export class MpesaComponent {
  readonly tabs = [{ id: 'payments', label: 'Payments' }, { id: 'messages', label: 'Raw messages' }] as const;
  readonly tab = signal<'payments' | 'messages'>('payments');
}
