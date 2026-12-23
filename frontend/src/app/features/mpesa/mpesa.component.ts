import { Component, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { IconComponent } from '../../shared/icon.component';
import { MpesaMessagesComponent } from './mpesa-messages.component';
import { MpesaPaymentsComponent } from './mpesa-payments.component';

/** M09/M14: separate Payments and Raw messages screens selected from the top menu's M-Pesa submenu. */
@Component({
  selector: 'app-mpesa', imports: [IconComponent, MpesaPaymentsComponent, MpesaMessagesComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="mpesa" class="h-6 w-6 text-blue-700" />M-Pesa<span class="font-normal text-slate-400" aria-hidden="true">›</span>{{ section === 'messages' ? 'Raw messages' : 'Payments' }}</h1>
    </header>
    @if (section === 'payments') {
      <app-mpesa-payments />
    } @else {
      <app-mpesa-messages />
    }
  `
})
export class MpesaComponent {
  readonly section: 'payments' | 'messages' = inject(ActivatedRoute).snapshot.data['section'] === 'messages' ? 'messages' : 'payments';
}
