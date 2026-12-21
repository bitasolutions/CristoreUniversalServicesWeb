import { DecimalPipe } from '@angular/common';
import { Component, ElementRef, inject, input, OnDestroy, output, signal, viewChild, viewChildren } from '@angular/core';
import { ApiError } from '../../api';
import { BillingService, RegularCustomer } from './billing.service';

let nextPickerId = 0;

/**
 * Searchable regular-customer dropdown for receiving a payment, the same look as the invoice credit-customer picker: a combobox field with an open/close
 * chevron and a clear X, and a panel of customer cards (name, estate · house, phone and status tags, account, balance of the latest year). Searches the server as the user
 * types (debounced); arrow keys move, Enter picks, Escape closes without closing the host dialog. The host owns the chosen customer.
 */
@Component({
  selector: 'app-regular-customer-picker', imports: [DecimalPipe],
  host: { class: 'block' },
  template: `
    <div class="relative" (focusout)="onFocusOut($event)">
      <div class="flex min-h-10 items-center gap-2 rounded-md border bg-white px-2 text-sm"
        [class]="disabled() ? 'border-slate-300 bg-slate-50' : isOpen() ? 'border-blue-500 ring-1 ring-blue-500' : invalid() ? 'border-red-400' : 'border-slate-300'">
        <button type="button" class="shrink-0 rounded p-1 text-slate-500 hover:text-slate-800 disabled:opacity-40" tabindex="-1" [disabled]="disabled()"
          [attr.aria-label]="isOpen() ? 'Close customer list' : 'Open customer list'" (click)="toggle()">
          <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
            <path [attr.d]="isOpen() ? 'm18 15-6-6-6 6' : 'm6 9 6 6 6-6'" /></svg>
        </button>
        <input #search class="min-w-0 grow border-0 bg-transparent p-0 text-sm shadow-none outline-none focus:ring-0" type="text" role="combobox" autocomplete="off" maxlength="100"
          aria-label="Customer" aria-autocomplete="list" [attr.aria-expanded]="isOpen()" [attr.aria-controls]="listId" [attr.aria-invalid]="invalid()"
          [attr.aria-activedescendant]="isOpen() && highlighted() >= 0 ? listId + '-' + highlighted() : null"
          [placeholder]="value()?.name || placeholder()" [value]="text()" [disabled]="disabled()" [attr.data-dialog-initial-focus]="autofocus() ? '' : null"
          (click)="openList()" (input)="onInput($any($event.target).value)" (keydown)="onKeydown($event)" />
        @if (value() && !disabled()) {
          <button type="button" class="shrink-0 px-1 text-lg leading-none text-orange-500 hover:text-red-600" aria-label="Clear customer" title="Clear customer" (click)="clear()">×</button>
        }
      </div>
      @if (isOpen()) {
        <div class="absolute left-0 top-full z-40 mt-1 w-full min-w-[20rem] max-w-[90vw] rounded-md border border-slate-200 bg-white shadow-lg">
          <div class="flex items-center justify-between border-b border-slate-200 px-3 py-2 text-xs">
            <span class="text-slate-500">Search Field: <span class="font-semibold text-slate-700">Name, Account, House, Phone</span></span>
            <button type="button" class="px-1 text-base leading-none text-slate-400 hover:text-red-600" aria-label="Close customer list" (click)="close()">×</button>
          </div>
          <ul class="max-h-80 overflow-y-auto p-1.5" role="listbox" [id]="listId" aria-label="Customers">
            @if (loading() && items().length === 0) { <li class="px-3 py-4 text-center text-sm text-slate-500" role="status">Searching…</li> }
            @else if (error()) { <li class="px-3 py-4 text-center text-sm text-red-800" role="alert">{{ error() }}</li> }
            @else {
              @for (c of items(); track c.account; let i = $index) {
                <li>
                  <button #option type="button" role="option" tabindex="-1" [id]="listId + '-' + i" [attr.aria-selected]="c.account === value()?.account"
                    class="mb-1 flex w-full flex-col gap-1.5 rounded-md border-l-4 px-3 py-2 text-left"
                    [class]="i === highlighted() ? 'border-blue-600 bg-blue-50' : c.account === value()?.account ? 'border-blue-300 bg-white' : 'border-transparent bg-white hover:bg-slate-50'"
                    (mousedown)="$event.preventDefault()" (mouseenter)="highlighted.set(i)" (click)="pick(c)">
                    <span class="text-sm font-semibold text-slate-900">{{ c.name }}</span>
                    <span class="flex flex-wrap gap-1.5 text-xs">
                      @if (c.status !== 'Active') { <span class="rounded-full bg-amber-100 px-2 py-0.5 font-medium text-amber-900">{{ c.status }}</span> }
                      @if (c.estateName || c.houseNo) {
                        <span class="rounded-full bg-blue-100 px-2 py-0.5 font-medium text-blue-800">{{ c.estateName }}@if (c.estateName && c.houseNo) { · }{{ c.houseNo }}</span>
                      }
                      @if (c.contact) { <span class="rounded-full bg-slate-100 px-2 py-0.5 text-slate-700">{{ c.contact }}</span> }
                    </span>
                    <span class="flex items-center justify-between gap-3 text-xs text-slate-600">
                      <span class="flex items-center gap-1">
                        <svg viewBox="0 0 24 24" class="h-3.5 w-3.5 text-slate-400" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                          <path d="M20.6 13.4 13.4 20.6a2 2 0 0 1-2.8 0L3 13V3h10l7.6 7.6a2 2 0 0 1 0 2.8Z" /><circle cx="7.5" cy="7.5" r="1.5" /></svg>
                        <span class="font-medium">Account:</span> {{ c.account }}</span>
                      <span class="flex items-center gap-1">
                        <svg viewBox="0 0 24 24" class="h-3.5 w-3.5 text-slate-400" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                          <circle cx="12" cy="12" r="9" /><path d="M15 9.5c-.5-1-1.6-1.5-3-1.5-1.7 0-3 .8-3 2s1.3 1.7 3 2 3 .8 3 2-1.3 2-3 2c-1.4 0-2.5-.5-3-1.5M12 6v2m0 8v2" /></svg>
                        <span class="font-medium">Balance{{ c.year ? ' ' + c.year : '' }}:</span>
                        @if (c.balance === null) { <strong class="text-slate-500">no year</strong> }
                        @else { <strong class="tabular-nums" [class]="c.balance > 0 ? 'text-red-700' : 'text-emerald-700'">{{ c.balance | number: '1.2-2' }}</strong> }</span>
                    </span>
                  </button>
                </li>
              } @empty {
                <li class="px-3 py-4 text-center text-sm text-slate-500">{{ emptyText() }}</li>
              }
            }
          </ul>
        </div>
      }
    </div>`
})
export class RegularCustomerPickerComponent implements OnDestroy {
  private readonly billing = inject(BillingService);
  readonly listId = `regular-customer-list-${++nextPickerId}`;
  /** The chosen customer, owned by the host. */
  readonly value = input<RegularCustomer | null>(null);
  readonly placeholder = input('Search by name, account, phone or house…');
  readonly emptyText = input('No customer with a billing year matches.');
  readonly invalid = input(false);
  readonly disabled = input(false);
  readonly autofocus = input(false);
  readonly picked = output<RegularCustomer | null>();
  readonly text = signal('');
  readonly isOpen = signal(false);
  readonly loading = signal(false);
  readonly error = signal('');
  readonly items = signal<RegularCustomer[]>([]);
  readonly highlighted = signal(-1);
  private readonly input = viewChild<ElementRef<HTMLInputElement>>('search');
  private readonly options = viewChildren<ElementRef<HTMLButtonElement>>('option');
  private timer: ReturnType<typeof setTimeout> | undefined;
  private ticket = 0;

  ngOnDestroy(): void { clearTimeout(this.timer); }

  toggle(): void { if (this.isOpen()) this.close(); else { this.openList(); this.input()?.nativeElement.focus(); } }
  openList(): void {
    if (this.disabled() || this.isOpen()) return;
    this.isOpen.set(true); void this.search(this.text());
  }
  close(): void { this.isOpen.set(false); this.highlighted.set(-1); this.text.set(''); }
  /** Clears the choice and opens the list for a new search. */
  clear(): void { this.text.set(''); this.picked.emit(null); this.isOpen.set(false); this.openList(); this.input()?.nativeElement.focus(); }
  /** Focus left the picker (a click elsewhere in the dialog): close the list, keep the choice. */
  onFocusOut(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (!next || !(event.currentTarget as HTMLElement).contains(next)) this.close();
  }

  onInput(value: string): void {
    this.text.set(value); this.isOpen.set(true); clearTimeout(this.timer);
    this.timer = setTimeout(() => void this.search(value), 300);
  }

  onKeydown(event: KeyboardEvent): void {
    const count = this.items().length;
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (!this.isOpen()) { this.openList(); return; }
      if (count) { this.highlighted.update(i => Math.min(i + 1, count - 1)); this.scrollToHighlighted(); }
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (count) { this.highlighted.update(i => Math.max(i - 1, 0)); this.scrollToHighlighted(); }
    } else if (event.key === 'Enter') {
      // Never submits the host form: Enter only picks from an open list.
      event.preventDefault();
      if (!this.isOpen()) return;
      const c = this.items()[this.highlighted()];
      if (c) this.pick(c);
    } else if (event.key === 'Escape' && this.isOpen()) {
      // Close only the list: the host dialog must not see this Escape.
      event.preventDefault(); event.stopPropagation(); this.close();
    }
  }

  pick(c: RegularCustomer): void { this.picked.emit(c); this.close(); }

  private scrollToHighlighted(): void { this.options()[this.highlighted()]?.nativeElement.scrollIntoView({ block: 'nearest' }); }

  private async search(term: string): Promise<void> {
    const ticket = ++this.ticket;
    this.loading.set(true); this.error.set('');
    try {
      const list = await this.billing.customers(term.trim());
      if (ticket !== this.ticket) return;
      this.items.set(list);
      const current = list.findIndex(c => c.account === this.value()?.account);
      this.highlighted.set(list.length ? Math.max(current, 0) : -1);
    } catch (error) {
      if (ticket === this.ticket) { this.items.set([]); this.error.set(error instanceof ApiError ? error.message : 'Customers could not be loaded.'); }
    } finally { if (ticket === this.ticket) this.loading.set(false); }
  }
}
