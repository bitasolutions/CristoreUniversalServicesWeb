import { DatePipe } from '@angular/common';
import { Component, OnDestroy, OnInit, signal } from '@angular/core';
import { inject } from '@angular/core';
import { ApiError, MpesaMessage } from '../../api';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { localDay } from './mpesa-payments.component';
import { MpesaService } from './mpesa.service';

const PAGE = 15;

/** Port of desktop MpesaFullMessages: raw M-Pesa SMS for a day (today by default) and/or containing a text; clear the day to search all days. */
@Component({
  selector: 'app-mpesa-messages', imports: [DatePipe, IconComponent, RecordsPagerComponent], host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-end gap-2 px-4 pb-3">
      <label class="w-40 text-xs text-slate-600">Day<input class="mt-1" type="date" [value]="day()" (change)="setDay($any($event.target).value)" /></label>
      <label class="min-w-44 max-w-80 flex-1"><span class="sr-only">Search messages</span>
        <input type="search" placeholder="Text in the message (clear the day to search all days)" [value]="search()" (input)="onSearch($any($event.target).value)" maxlength="100" autocomplete="off" />
      </label>
      <button type="button" class="secondary ml-auto" [disabled]="loading()" (click)="reload()">Refresh</button>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Raw M-Pesa messages">
      <app-records-pager [loaded]="items().length" [total]="total()" [hasMore]="items().length < (total() ?? 0)" [busy]="loading()" (more)="more()" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Raw M-Pesa messages table">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="reload()">Try again</button>
          </div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading messages…</p>
        } @else if (items().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="messages" class="h-10 w-10 text-slate-400" /><p>No M-Pesa messages for this day or text.</p>
          </div>
        } @else {
          <table class="w-full min-w-[720px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="w-44 px-3 py-2">Received</th><th scope="col" class="px-3 py-2">Message</th><th scope="col" class="w-20 px-3 py-2 text-right">Used</th></tr>
            </thead>
            <tbody>
              @for (m of items(); track m.id) {
                <tr class="border-t border-slate-100 align-top hover:bg-blue-50/60">
                  <td class="whitespace-nowrap px-3 py-2 tabular-nums">{{ m.date ? (m.date | date: 'dd MMM yyyy HH:mm') : '-' }}</td>
                  <td class="break-words px-3 py-2 text-slate-800">{{ m.message || '-' }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ m.used ?? '-' }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
  `
})
export class MpesaMessagesComponent implements OnInit, OnDestroy {
  private readonly mpesa = inject(MpesaService);
  readonly day = signal(localDay());
  readonly search = signal('');
  readonly items = signal<MpesaMessage[]>([]);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  private request = 0;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  ngOnInit(): void { void this.reload(); }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); }
  setDay(v: string): void { this.day.set(v); void this.reload(); }
  onSearch(v: string): void { this.search.set(v); clearTimeout(this.searchTimer); this.searchTimer = setTimeout(() => void this.reload(), 400); }
  async reload(): Promise<void> { await this.fetch(0); }
  async more(): Promise<void> { if (!this.loading()) await this.fetch(this.items().length); }

  private async fetch(skip: number): Promise<void> {
    const ticket = ++this.request;
    this.loading.set(true); this.error.set('');
    if (skip === 0) { this.items.set([]); this.total.set(null); }
    try {
      const page = await this.mpesa.messages(this.day(), this.search(), skip, PAGE);
      if (ticket !== this.request) return;
      this.items.set(skip === 0 ? page.items : [...this.items(), ...page.items.filter(i => !this.items().some(x => x.id === i.id))]);
      this.total.set(page.total);
    } catch (error) {
      if (ticket === this.request) this.error.set(error instanceof ApiError ? (error.detail || error.message) : 'M-Pesa messages could not be loaded.');
    } finally { if (ticket === this.request) this.loading.set(false); }
  }
}
