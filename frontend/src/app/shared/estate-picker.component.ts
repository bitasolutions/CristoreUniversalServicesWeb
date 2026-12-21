import { DecimalPipe } from '@angular/common';
import { Component, computed, ElementRef, input, output, signal, viewChild, viewChildren } from '@angular/core';
import { Estate } from '../api';

let nextPickerId = 0;

/**
 * Searchable estate dropdown (same look as the credit-customer picker): a combobox field with an open/close chevron and a clear X,
 * and a panel of estate cards (name, code, charges). Filters the host's estate list as the user types (name or code). Arrow keys
 * move, Enter picks, Escape closes the list without closing a host dialog. allLabel adds an "all estates" choice (value null);
 * without it, clearing leaves no estate chosen. The host owns the chosen estate id.
 */
@Component({
  selector: 'app-estate-picker', imports: [DecimalPipe],
  host: { class: 'block' },
  template: `
    <div class="relative" (focusout)="onFocusOut($event)">
      <div class="flex min-h-10 items-center gap-2 rounded-md border bg-white px-2 text-sm"
        [class]="disabled() ? 'border-slate-300 bg-slate-50' : isOpen() ? 'border-blue-500 ring-1 ring-blue-500' : invalid() ? 'border-red-400' : 'border-slate-300'">
        <button type="button" class="shrink-0 rounded p-1 text-slate-500 hover:text-slate-800 disabled:opacity-40" tabindex="-1" [disabled]="disabled()"
          [attr.aria-label]="isOpen() ? 'Close estate list' : 'Open estate list'" (click)="toggle()">
          <svg viewBox="0 0 24 24" class="h-4 w-4" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
            <path [attr.d]="isOpen() ? 'm18 15-6-6-6 6' : 'm6 9 6 6 6-6'" /></svg>
        </button>
        <input #search class="min-w-0 grow border-0 bg-transparent p-0 text-sm shadow-none outline-none focus:ring-0" type="text" role="combobox" autocomplete="off" maxlength="100"
          [attr.aria-label]="label()" aria-autocomplete="list" [attr.aria-expanded]="isOpen()" [attr.aria-controls]="listId" [attr.aria-invalid]="invalid()"
          [attr.aria-activedescendant]="isOpen() && highlighted() >= 0 ? listId + '-' + highlighted() : null"
          [placeholder]="chosen() ? chosen()!.name : (allLabel() || placeholder())" [value]="text()" [disabled]="disabled()"
          (click)="openList()" (input)="onInput($any($event.target).value)" (keydown)="onKeydown($event)" />
        @if (value() !== null && !disabled()) {
          <button type="button" class="shrink-0 px-1 text-lg leading-none text-orange-500 hover:text-red-600" aria-label="Clear estate" title="Clear estate" (click)="clear()">×</button>
        }
      </div>
      @if (isOpen()) {
        <div class="absolute left-0 top-full z-40 mt-1 w-full min-w-[20rem] max-w-[90vw] rounded-md border border-slate-200 bg-white shadow-lg">
          <div class="flex items-center justify-between border-b border-slate-200 px-3 py-2 text-xs">
            <span class="text-slate-500">Search Field: <span class="font-semibold text-slate-700">Name, Code</span></span>
            <button type="button" class="px-1 text-base leading-none text-slate-400 hover:text-red-600" aria-label="Close estate list" (click)="close()">×</button>
          </div>
          <ul class="max-h-80 overflow-y-auto p-1.5" role="listbox" [id]="listId" aria-label="Estates">
            @if (loading()) { <li class="px-3 py-4 text-center text-sm text-slate-500" role="status">Loading estates…</li> }
            @else {
              @for (e of matches(); track e?.id ?? 0; let i = $index) {
                <li>
                  <button #option type="button" role="option" tabindex="-1" [id]="listId + '-' + i" [attr.aria-selected]="(e?.id ?? null) === value()"
                    class="mb-1 flex w-full flex-col gap-1.5 rounded-md border-l-4 px-3 py-2 text-left"
                    [class]="i === highlighted() ? 'border-blue-600 bg-blue-50' : (e?.id ?? null) === value() ? 'border-blue-300 bg-white' : 'border-transparent bg-white hover:bg-slate-50'"
                    (mousedown)="$event.preventDefault()" (mouseenter)="highlighted.set(i)" (click)="pick(e)">
                    @if (e) {
                      <span class="text-sm font-semibold text-slate-900">{{ e.name }}</span>
                      <span class="flex items-center justify-between gap-3 text-xs text-slate-600">
                        <span><span class="font-medium">Code:</span> {{ e.code }}</span>
                        <span><span class="font-medium">Charges:</span> <strong class="tabular-nums text-blue-700">{{ e.charges | number: '1.2-2' }}</strong></span>
                      </span>
                    } @else {
                      <span class="text-sm font-semibold text-slate-900">{{ allLabel() }}</span>
                    }
                  </button>
                </li>
              } @empty {
                <li class="px-3 py-4 text-center text-sm text-slate-500">No estate matches.</li>
              }
            }
          </ul>
        </div>
      }
    </div>`
})
export class EstatePickerComponent {
  readonly listId = `estate-list-${++nextPickerId}`;
  readonly estates = input<Estate[]>([]);
  /** The chosen estate id, owned by the host; null = none (or "all" when allLabel is set). */
  readonly value = input<number | null>(null);
  /** When set, the list starts with this choice and picking it emits null (e.g. "All estates"). */
  readonly allLabel = input('');
  readonly placeholder = input('Search estates…');
  readonly label = input('Estate');
  readonly loading = input(false);
  readonly invalid = input(false);
  readonly disabled = input(false);
  readonly picked = output<number | null>();
  readonly text = signal('');
  readonly isOpen = signal(false);
  readonly highlighted = signal(-1);
  readonly chosen = computed(() => this.estates().find(e => e.id === this.value()) ?? null);
  /** null entries stand for the allLabel choice. */
  readonly matches = computed<(Estate | null)[]>(() => {
    const term = this.text().trim().toLowerCase();
    const found = this.estates().filter(e => !term || e.name.toLowerCase().includes(term) || e.code.toLowerCase().includes(term));
    return this.allLabel() && !term ? [null, ...found] : found;
  });
  private readonly input = viewChild<ElementRef<HTMLInputElement>>('search');
  private readonly options = viewChildren<ElementRef<HTMLButtonElement>>('option');

  toggle(): void { if (this.isOpen()) this.close(); else { this.openList(); this.input()?.nativeElement.focus(); } }
  openList(): void {
    if (this.disabled() || this.isOpen()) return;
    this.isOpen.set(true); this.highlightCurrent();
  }
  close(): void { this.isOpen.set(false); this.highlighted.set(-1); this.text.set(''); }
  /** Clears the choice and opens the list for a new search. */
  clear(): void { this.text.set(''); this.picked.emit(null); this.isOpen.set(false); this.openList(); this.input()?.nativeElement.focus(); }
  onFocusOut(event: FocusEvent): void {
    const next = event.relatedTarget as Node | null;
    if (!next || !(event.currentTarget as HTMLElement).contains(next)) this.close();
  }
  onInput(value: string): void { this.text.set(value); this.isOpen.set(true); this.highlighted.set(this.matches().length ? 0 : -1); }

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
      // Never submits the host form: Enter only picks from an open list.
      event.preventDefault();
      if (!this.isOpen()) return;
      const i = this.highlighted();
      if (i >= 0 && i < count) this.pick(this.matches()[i]);
    } else if (event.key === 'Escape' && this.isOpen()) {
      // Close only the list: a host dialog must not see this Escape.
      event.preventDefault(); event.stopPropagation(); this.close();
    }
  }

  pick(e: Estate | null): void { this.picked.emit(e?.id ?? null); this.close(); }

  private highlightCurrent(): void {
    const list = this.matches();
    const current = list.findIndex(e => (e?.id ?? null) === this.value());
    this.highlighted.set(list.length ? Math.max(current, 0) : -1);
  }
  private scrollToHighlighted(): void { this.options()[this.highlighted()]?.nativeElement.scrollIntoView({ block: 'nearest' }); }
}
