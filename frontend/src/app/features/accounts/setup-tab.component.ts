import { DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { AccountsService, Service, Supplier } from './accounts.service';
import { SetupDialogComponent, SetupItem, SetupKind } from './setup-dialog.component';

const PAGE = 15;
const NEW_LABEL: Record<SetupKind, string> = { type: 'New expense type', service: 'New service', supplier: 'New supplier' };

/** M11 simple lists: expense types, services (with charges) and suppliers (with phone and what is owed). Search, New, Edit. */
@Component({
  selector: 'app-setup-tab', imports: [DecimalPipe, IconComponent, RecordsPagerComponent, SetupDialogComponent], host: { class: 'flex min-h-0 flex-1 flex-col' },
  template: `
    <div class="flex shrink-0 flex-wrap items-center gap-2 px-4 pb-3">
      <label class="min-w-44 max-w-72 flex-1"><span class="sr-only">Search</span>
        <input type="search" placeholder="Search name" [value]="filter()" (input)="setFilter($any($event.target).value)" maxlength="100" autocomplete="off" />
      </label>
      <div class="ml-auto flex gap-2">
        <button type="button" class="secondary" [disabled]="loading()" (click)="load()">Refresh</button>
        @if (canWrite()) { <button type="button" class="primary" (click)="edit(null)">{{ newLabel() }}</button> }
      </div>
    </div>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" [attr.aria-label]="newLabel().replace('New ', '') + ' list'">
      <app-records-pager [loaded]="visible().length" [total]="loading() || error() ? null : filtered().length" [hasMore]="visible().length < filtered().length" (more)="shown.set(shown() + PAGE)" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0">
        @if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert"><p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="load()">Try again</button></div>
        } @else if (loading() && items().length === 0) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading…</p>
        } @else if (filtered().length === 0) {
          <p class="p-10 text-center text-sm text-slate-500">@if (filter()) { Nothing matches “{{ filter() }}”. Clear or change the search. } @else { Nothing here yet.@if (canWrite()) { Use <strong>{{ newLabel() }}</strong> to add one.} }</p>
        } @else {
          <table class="w-full min-w-[520px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="px-3 py-2">Name</th>
                @if (kind() === 'service') { <th scope="col" class="w-36 px-3 py-2 text-right">Charges</th> }
                @if (kind() === 'supplier') { <th scope="col" class="px-3 py-2">Phone</th><th scope="col" class="px-3 py-2">Notes</th><th scope="col" class="w-32 px-3 py-2 text-right">Owed</th><th scope="col" class="w-24 px-3 py-2">Status</th> }
                <th scope="col" class="w-16 px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (i of visible(); track i.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60" (dblclick)="edit(i)">
                  <td class="px-3 py-2 font-semibold">{{ i.name }}</td>
                  @if (kind() === 'service') { <td class="px-3 py-2 text-right tabular-nums">{{ asService(i).charges | number: '1.2-2' }}</td> }
                  @if (kind() === 'supplier') {
                    <td class="whitespace-nowrap px-3 py-2">{{ asSupplier(i).phone || '-' }}</td>
                    <td class="max-w-0 truncate px-3 py-2 text-slate-600" [title]="asSupplier(i).notes || ''">{{ asSupplier(i).notes || '-' }}</td>
                    <td class="px-3 py-2 text-right tabular-nums" [class.font-semibold]="asSupplier(i).owed > 0">{{ asSupplier(i).owed ? (asSupplier(i).owed | number: '1.2-2') : '-' }}</td>
                    <td class="px-3 py-2"><span class="rounded px-1.5 py-0.5 text-xs" [class]="asSupplier(i).active ? 'bg-green-50 text-green-800' : 'bg-slate-100 text-slate-600'">{{ asSupplier(i).active ? 'Active' : 'Inactive' }}</span></td>
                  }
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="edit(i)" [attr.title]="canWrite() ? 'Edit' : 'View'" [attr.aria-label]="(canWrite() ? 'Edit ' : 'View ') + i.name">
                      <app-icon [name]="canWrite() ? 'edit' : 'view'" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-setup-dialog [open]="dialogOpen()" [kind]="kind()" [item]="selected()" [canWrite]="canWrite()" (saved)="load()" (closed)="dialogOpen.set(false)" />
  `
})
export class SetupTabComponent {
  private readonly auth = inject(AuthService);
  private readonly accounts = inject(AccountsService);
  readonly kind = input.required<SetupKind>();
  readonly canWrite = computed(() => this.auth.can(this.kind() === 'service' ? 'services.write' : 'expenses.write'));
  readonly newLabel = computed(() => NEW_LABEL[this.kind()]);
  readonly items = signal<SetupItem[]>([]);
  readonly filter = signal('');
  readonly filtered = computed(() => { const t = this.filter().trim().toLowerCase(); return t ? this.items().filter(i => i.name.toLowerCase().includes(t)) : this.items(); });
  readonly PAGE = PAGE;
  /** Rows shown so far; More adds another page, a new search or list starts again at one page. */
  readonly shown = signal(PAGE);
  readonly visible = computed(() => this.filtered().slice(0, this.shown()));
  readonly loading = signal(false);
  readonly error = signal('');
  readonly dialogOpen = signal(false);
  readonly selected = signal<SetupItem | null>(null);

  constructor() { effect(() => { this.kind(); untracked(() => { this.setFilter(''); void this.load(); }); }); }

  setFilter(value: string): void { this.filter.set(value); this.shown.set(PAGE); }
  asService(i: SetupItem): Service { return i as Service; }
  asSupplier(i: SetupItem): Supplier { return i as Supplier; }
  edit(i: SetupItem | null): void { this.selected.set(i); this.dialogOpen.set(true); }

  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try {
      const k = this.kind();
      this.items.set(k === 'type' ? await this.accounts.expenseTypes() : k === 'service' ? await this.accounts.services() : await this.accounts.suppliers());
    } catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The list could not be loaded.'); }
    finally { this.loading.set(false); }
  }
}
