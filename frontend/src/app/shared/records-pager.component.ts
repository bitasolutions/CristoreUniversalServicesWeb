import { Component, computed, input, output } from '@angular/core';

/** Adapted from salon shared/records-pager.component.ts. A missing total is indeterminate, never a guessed percentage. */
@Component({
  selector: 'app-records-pager', host: { class: 'block shrink-0' },
  template: `<div class="flex min-h-9 flex-wrap items-center gap-x-3 gap-y-1 border-b border-slate-200 px-3 py-1 text-xs text-slate-500">
    <span class="whitespace-nowrap">Records: <strong class="text-blue-700">{{ loaded() }}</strong>@if (total() !== null) { of {{ total() }} } @else { loaded }</span>
    <div class="h-1.5 w-20 shrink-0 overflow-hidden rounded-full bg-slate-200" role="progressbar" aria-label="Records shown" aria-valuemin="0" aria-valuemax="100"
      [attr.aria-valuenow]="percentage()" [attr.aria-valuetext]="percentage() === null ? loaded() + ' records loaded; total unavailable' : percentage() + '%'">
      @if (percentage() !== null) { <div class="h-1.5 rounded-full bg-blue-600" [style.width.%]="percentage()"></div> }
      @else { <div class="h-1.5 w-full animate-pulse rounded-full bg-blue-600/35 motion-reduce:animate-none"></div> }
    </div>
    <span class="whitespace-nowrap">{{ percentage() === null ? '-' : percentage() + '%' }}</span>
    @if (hasMore()) {
      <button type="button" class="rounded border border-blue-300 bg-white px-2 py-0.5 font-semibold text-blue-700 hover:bg-blue-50" [disabled]="busy()" (click)="more.emit()">{{ busy() ? 'Loading…' : 'More…' }}</button>
    }
  </div>`
})
export class RecordsPagerComponent {
  readonly loaded = input(0);
  readonly total = input<number | null>(null);
  readonly hasMore = input(false);
  readonly busy = input(false);
  readonly more = output<void>();
  readonly percentage = computed(() => {
    const total = this.total();
    return total === null ? null : total === 0 ? 100 : Math.min(100, Math.round(this.loaded() / total * 100));
  });
}
