import { Component, computed, inject } from '@angular/core';
import { formatDay } from '../core/licence';
import { LicenceService } from '../core/licence.service';

/**
 * Owner 29 Dec 2026: licence banner under the top bar after sign-in. Grey while active (can be closed for this sign-in),
 * amber when 5 days or fewer are left, red once expired (the company is view only until Cristore renews it).
 */
@Component({
  selector: 'app-licence-banner', host: { class: 'block shrink-0' },
  template: `
    @if (banner(); as b) {
      <div class="flex shrink-0 items-center gap-3 border-b px-4 py-1.5 text-sm" [class]="b.tone" [attr.role]="b.alert ? 'alert' : 'status'" data-licence-banner>
        <span class="min-w-0 [overflow-wrap:anywhere]">{{ b.text }}</span>
        @if (b.closable) {
          <button type="button" class="ml-auto shrink-0 rounded px-2 text-slate-600 hover:bg-slate-200" aria-label="Close licence notice" (click)="licence.dismissed.set(true)">✕</button>
        }
      </div>
    }`
})
export class LicenceBannerComponent {
  readonly licence = inject(LicenceService);
  readonly banner = computed(() => {
    const l = this.licence.licence();
    if (!l || l.state === 'NotSet' || !l.endsOn) return null;
    const day = formatDay(l.endsOn);
    switch (l.state) {
      case 'Expired':
        return { tone: 'border-red-300 bg-red-50 text-red-900 font-medium', alert: true, closable: false,
          text: `Licence expired on ${day}. View only — you can look, print and export, but not save changes. Contact Cristore to renew.` };
      case 'EndsSoon': {
        const left = l.daysLeft ?? 0;
        const when = left === 0 ? 'today' : `in ${left} day${left === 1 ? '' : 's'}`;
        return { tone: 'border-amber-300 bg-amber-50 text-amber-950', alert: true, closable: false,
          text: `Licence ends ${when} (${day}). Contact Cristore to renew.` };
      }
      default:
        return this.licence.dismissed() ? null
          : { tone: 'border-slate-200 bg-slate-50 text-slate-700', alert: false, closable: true, text: `Licence active until ${day}.` };
    }
  });
}
