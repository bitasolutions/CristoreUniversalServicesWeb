import { DecimalPipe } from '@angular/common';
import { Component, computed, ElementRef, input, output, signal, viewChild, viewChildren } from '@angular/core';
import { Service } from '../accounts/accounts.service';

/**
 * Invoice entry-row item field (salon product-picker pattern): type to filter the services price list, or keep typing a free
 * description. Picking a service fills the description and price in the host. Enter picks the highlighted service, or, with the
 * list closed, asks the host to add the entry. Escape closes only the list.
 */
@Component({
  selector: 'app-service-picker', imports: [DecimalPipe],
  host: { class: 'block' },
  template: `
    <div class="relative" (focusout)="onFocusOut($event)">
      <div class="flex min-h-9 items-center gap-2 rounded-md border bg-white px-2 text-sm"
        [class]="isOpen() ? 'border-blue-500 ring-1 ring-blue-500' : invalid() ? 'border-red-400' : 'border-slate-300'">
        @if (services().length) {
          <button type="button" class="shrink-0 rounded p-1 text-slate-500 hover:text-slate-800" tabindex="-1"
            [attr.aria-label]="isOpen() ? 'Close service list' : 'Open service list'" (click)="toggle()">
            <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <path [attr.d]="isOpen() ? 'm18 15-6-6-6 6' : 'm6 9 6 6 6-6'" /></svg>
          </button>
        }
        <input #field class="min-w-0 grow border-0 bg-transparent p-0 text-sm shadow-none outline-none focus:ring-0" type="text" autocomplete="off" maxlength="255"
          [attr.role]="services().length ? 'combobox' : null" [attr.aria-expanded]="services().length ? isOpen() : null" aria-label="Item description"
          [attr.aria-invalid]="invalid()" [placeholder]="services().length ? 'Search a service or type a description…' : 'Type a description…'"
          [value]="text()" (click)="openList()" (input)="onInput($any($event.target).value)" (keydown)="onKeydown($event)" />
        @if (text()) {
          <button type="button" class="shrink-0 px-1 text-lg leading-none text-orange-500 hover:text-red-600" aria-label="Clear item" title="Clear item" (click)="clear()">×</button>
        }
      </div>
      @if (isOpen()) {
        <div class="absolute left-0 top-full z-40 mt-1 w-[420px] max-w-[90vw] rounded-md border border-slate-200 bg-white shadow-lg">
          <div class="flex items-center justify-between border-b border-slate-200 px-3 py-2 text-xs">
            <span class="text-slate-500">Search Field: <span class="font-semibold text-slate-700">Name</span></span>
            <button type="button" class="px-1 text-base leading-none text-slate-400 hover:text-red-600" aria-label="Close service list" (click)="close()">×</button>
          </div>
          <ul class="max-h-72 overflow-y-auto py-1" role="listbox" aria-label="Services">
            @for (s of matches(); track s.id; let i = $index) {
              <li>
                <button #option type="button" role="option" tabindex="-1" [attr.aria-selected]="i === highlighted()"
                  class="flex w-full items-center justify-between gap-3 border-b border-slate-100 px-3 py-2 text-left"
                  [class]="i === highlighted() ? 'bg-blue-100' : 'hover:bg-slate-50'"
                  (mousedown)="$event.preventDefault()" (mouseenter)="highlighted.set(i)" (click)="pick(s)">
                  <span class="text-sm font-semibold text-slate-900">{{ s.name }}</span>
                  <span class="shrink-0 text-xs text-slate-500">Price: <strong class="tabular-nums text-blue-800">{{ s.charges | number: '1.2-2' }}</strong></span>
                </button>
              </li>
            } @empty {
              <li class="px-3 py-4 text-center text-sm text-slate-500">No service matches. The typed text is used as the description.</li>
            }
          </ul>
        </div>
      }
    </div>`
})
export class ServicePickerComponent {
  readonly services = input<Service[]>([]);
  /** The entry description, owned by the host. */
  readonly text = input('');
  readonly invalid = input(false);
  readonly textChange = output<string>();
  readonly picked = output<Service>();
  /** Enter with the list closed: the host adds the entry. */
  readonly commit = output<void>();
  readonly isOpen = signal(false);
  readonly highlighted = signal(-1);
  readonly matches = computed(() => {
    const term = this.text().trim().toLowerCase();
    return term ? this.services().filter(s => s.name.toLowerCase().includes(term)) : this.services();
  });
  private readonly field = viewChild<ElementRef<HTMLInputElement>>('field');
  private readonly options = viewChildren<ElementRef<HTMLButtonElement>>('option');

  focus(): void { this.field()?.nativeElement.focus(); }
  toggle(): void { if (this.isOpen()) this.close(); else { this.openList(); this.focus(); } }
  openList(): void { if (this.services().length && !this.isOpen()) { this.isOpen.set(true); this.highlighted.set(this.matches().length ? 0 : -1); } }
  close(): void { this.isOpen.set(false); this.highlighted.set(-1); }
  clear(): void { this.textChange.emit(''); this.close(); this.focus(); }
  onFocusOut(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (!next || !(event.currentTarget as HTMLElement).contains(next)) this.close();
  }
  onInput(value: string): void {
    this.textChange.emit(value);
    if (this.services().length) { this.isOpen.set(true); this.highlighted.set(this.matchCount(value) ? 0 : -1); }
  }
  onKeydown(event: KeyboardEvent): void {
    const count = this.matches().length;
    if (event.key === 'ArrowDown') {
      event.preventDefault();
      if (!this.isOpen()) { this.openList(); return; }
      if (count) { this.highlighted.update(i => Math.min(i + 1, count - 1)); this.scrollToHighlighted(); }
    } else if (event.key === 'ArrowUp') {
      event.preventDefault();
      if (count) { this.highlighted.update(i => Math.max(i - 1, 0)); this.scrollToHighlighted(); }
    } else if (event.key === 'Enter') {
      event.preventDefault();
      const s = this.isOpen() ? this.matches()[this.highlighted()] : undefined;
      if (s) this.pick(s); else { this.close(); this.commit.emit(); }
    } else if (event.key === 'Escape' && this.isOpen()) {
      event.preventDefault(); event.stopPropagation(); this.close();
    }
  }
  pick(s: Service): void { this.picked.emit(s); this.close(); }
  private matchCount(value: string): number { const t = value.trim().toLowerCase(); return this.services().filter(s => s.name.toLowerCase().includes(t)).length; }
  private scrollToHighlighted(): void { this.options()[this.highlighted()]?.nativeElement.scrollIntoView({ block: 'nearest' }); }
}
