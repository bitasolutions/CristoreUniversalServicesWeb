import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { ApiError, Estate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { EstateDialogComponent } from './estate-dialog.component';
import { EstatesService } from './estates.service';
import { ImportDialogComponent } from '../../shared/import-dialog.component';
import { DialogService } from '../../shared/dialog.service';

const PAGE = 15;

/** Port of desktop EstatesList: grid of Id/Estate No/Estate/Numbering/Charges, filter, New, View/double-click. */
@Component({
  selector: 'app-estates', imports: [DecimalPipe, IconComponent, RecordsPagerComponent, EstateDialogComponent, ImportDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="estates" class="h-6 w-6 text-blue-700" />Estates</h1>
      <div class="ml-auto flex min-w-0 flex-1 flex-wrap items-center justify-end gap-2">
        <label class="min-w-40 max-w-72 flex-1"><span class="sr-only">Search estates by code or name</span>
          <input type="search" placeholder="Search code or name" [value]="filter()" (input)="setFilter($any($event.target).value)" autocomplete="off" />
        </label>
        <button type="button" class="secondary" [disabled]="loading()" (click)="load()">Refresh</button>
        @if (canWrite()) { <button type="button" class="secondary" (click)="importOpen.set(true)">Import from Excel</button> }
        @if (canWrite()) { <button type="button" class="primary" (click)="openNew()">New estate</button> }
      </div>
    </header>
    <section class="mx-4 mb-4 flex min-h-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Estates list">
      <app-records-pager [loaded]="visible().length" [total]="loading() || error() ? null : filtered().length" [hasMore]="visible().length < filtered().length" (more)="shown.set(shown() + PAGE)" />
      <div class="min-h-0 flex-1 overflow-auto overscroll-contain" tabindex="0" aria-label="Estates table">
        @if (loading()) {
          <p class="p-8 text-center text-sm text-slate-500" role="status">Loading estates…</p>
        } @else if (error()) {
          <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
            <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="load()">Try again</button>
          </div>
        } @else if (filtered().length === 0) {
          <div class="flex flex-col items-center gap-2 p-10 text-center text-sm text-slate-500">
            <app-icon name="estates" class="h-10 w-10 text-slate-400" />
            @if (filter()) { <p>No estates match “{{ filter() }}”. Clear or change the search.</p> }
            @else { <p>No estates yet.@if (canWrite()) { Use <strong>New estate</strong> to add one.}</p> }
          </div>
        } @else {
          <table class="w-full min-w-[560px] border-collapse text-sm">
            <thead class="sticky top-0 z-[1] bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr>
                <th scope="col" class="w-16 px-3 py-2">ID</th><th scope="col" class="w-28 px-3 py-2">Estate no.</th><th scope="col" class="px-3 py-2">Estate</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Numbering</th><th scope="col" class="w-32 px-3 py-2 text-right">Charges</th>
                <th scope="col" class="w-20 px-3 py-2"><span class="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              @for (estate of visible(); track estate.id) {
                <tr class="border-t border-slate-100 hover:bg-blue-50/60" (dblclick)="openEstate(estate)">
                  <td class="px-3 py-2 text-slate-500 tabular-nums">{{ estate.id }}</td>
                  <td class="px-3 py-2 font-semibold">{{ estate.code }}</td>
                  <td class="max-w-0 truncate px-3 py-2" [title]="estate.name">{{ estate.name }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ estate.startNo }}</td>
                  <td class="px-3 py-2 text-right tabular-nums">{{ estate.charges | number: '1.2-2' }}</td>
                  <td class="px-3 py-1 text-right">
                    <button type="button" class="row-action" (click)="openEstate(estate)" [attr.title]="canWrite() ? 'Edit' : 'View'"
                      [attr.aria-label]="(canWrite() ? 'Edit estate ' : 'View estate ') + estate.code"><app-icon [name]="canWrite() ? 'edit' : 'view'" class="h-4 w-4" /></button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        }
      </div>
    </section>
    <app-estate-dialog [open]="dialogOpen()" [estate]="selected()" [canWrite]="canWrite()" (saved)="onSaved($event)" (closed)="dialogOpen.set(false)" />
    <app-import-dialog [open]="importOpen()" kind="estates" title="Import estates from Excel" (closed)="importOpen.set(false)" (saved)="imported($event)" />
  `
})
export class EstatesComponent implements OnInit {
  readonly PAGE = PAGE;
  private readonly auth = inject(AuthService);
  private readonly estates = inject(EstatesService);
  readonly canWrite = computed(() => this.auth.can('estates.write'));
  readonly all = signal<Estate[]>([]);
  readonly loading = signal(true);
  readonly error = signal('');
  readonly filter = signal('');
  readonly shown = signal(PAGE);
  readonly dialogOpen = signal(false);
  readonly importOpen = signal(false);
  private readonly dialogs = inject(DialogService);
  /** M34: the whole file was saved; show the new estates. */
  imported(count: number): void {
    this.importOpen.set(false); void this.load();
    this.dialogs.showMessage('Estates imported', `${count} ${count === 1 ? 'estate' : 'estates'} imported.`);
  }
  readonly selected = signal<Estate | null>(null);
  readonly filtered = computed(() => {
    const term = this.filter().trim().toLowerCase();
    return term ? this.all().filter(e => e.code.toLowerCase().includes(term) || e.name.toLowerCase().includes(term)) : this.all();
  });
  readonly visible = computed(() => this.filtered().slice(0, this.shown()));

  ngOnInit(): void { void this.load(); }

  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try { this.all.set(await this.estates.list()); this.shown.set(PAGE); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'Estates could not be loaded.'); }
    finally { this.loading.set(false); }
  }
  setFilter(value: string): void { this.filter.set(value); this.shown.set(PAGE); }
  openNew(): void { this.selected.set(null); this.dialogOpen.set(true); }
  openEstate(estate: Estate): void { this.selected.set(estate); this.dialogOpen.set(true); }
  onSaved(estate: Estate): void {
    // Reflect the server-confirmed row immediately, then refresh the list (desktop reloaded after the dialog).
    this.all.update(list => [...list.filter(e => e.id !== estate.id), estate].sort((a, b) => a.code.localeCompare(b.code)));
    void this.refreshQuietly();
  }
  private async refreshQuietly(): Promise<void> {
    try { this.all.set(await this.estates.list()); } catch { /* the visible row already reflects the confirmed save */ }
  }
}
