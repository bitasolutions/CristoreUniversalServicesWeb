import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ApiError, ImportFile, ImportResult } from '../api';
import { ImportKind, ImportsService } from '../features/imports/imports.service';
import { DialogComponent } from './dialog.component';

const MAX_BYTES = 5 * 1024 * 1024;

/** M34: download the template, check a filled .xlsx (every problem by row), then save the whole file when it has none. */
@Component({
  selector: 'app-import-dialog', imports: [DialogComponent],
  template: `
    <app-dialog [open]="open()" [title]="title()" [busy]="busy() !== ''" [wide]="true" (dismissed)="closed.emit()"
      description="Fill the template, check it, then save. Nothing is saved while any row has a problem.">
      <ol class="grid gap-4 text-sm">
        <li class="flex flex-wrap items-center gap-3">
          <span class="font-semibold">1. Template</span>
          <button type="button" class="secondary" [disabled]="busy() !== ''" (click)="download()">{{ busy() === 'template' ? 'Downloading…' : 'Download template' }}</button>
          <span class="text-slate-600">Keep the headers. Row 2 is a grey example that is skipped; fill from row 3.</span>
        </li>
        <li class="flex flex-wrap items-center gap-3">
          <label class="font-semibold" for="import-file">2. Filled file (.xlsx)</label>
          <input id="import-file" type="file" accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" class="max-w-96"
            [disabled]="busy() !== ''" (change)="pick($any($event.target).files?.[0] ?? null)" />
          <button type="button" class="primary" [disabled]="!file() || busy() !== ''" (click)="check()">{{ busy() === 'check' ? 'Checking…' : 'Check file' }}</button>
        </li>
      </ol>
      @if (error()) { <p class="mt-3 rounded border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800" role="alert">{{ error() }}</p> }
      @if (result(); as r) {
        @if (r.errors.length === 0) {
          <p class="mt-3 rounded border border-green-200 bg-green-50 px-3 py-2 text-sm text-green-900" role="status">{{ r.rows }} rows checked. No problems found.</p>
        } @else {
          <p class="mt-3 text-sm font-semibold text-red-800" role="status">{{ r.rows }} rows checked. {{ r.errors.length }} {{ r.errors.length === 1 ? 'problem' : 'problems' }} to fix in the file, then check again.</p>
          <div class="mt-2 max-h-72 overflow-auto overscroll-contain rounded border border-slate-300" tabindex="0" aria-label="Problems found">
            <table class="w-full text-left text-sm">
              <thead class="sticky top-0 bg-slate-100"><tr><th class="px-2 py-1 w-16">Row</th><th class="px-2 py-1 w-40">Column</th><th class="px-2 py-1">Problem</th></tr></thead>
              <tbody>
                @for (e of r.errors; track $index) { <tr class="border-t border-slate-200"><td class="px-2 py-1">{{ e.row }}</td><td class="px-2 py-1">{{ e.column || '-' }}</td><td class="px-2 py-1">{{ e.message }}</td></tr> }
              </tbody>
            </table>
          </div>
        }
      }
      <div dialog-actions class="flex w-full justify-end gap-2">
        <button type="button" class="primary" [disabled]="!canSave() || busy() !== ''" (click)="save()">{{ busy() === 'save' ? 'Saving…' : 'Save ' + (result()?.rows ?? 0) + ' rows' }}</button>
        <button type="button" class="secondary" [disabled]="busy() !== ''" (click)="closed.emit()">Close</button>
      </div>
    </app-dialog>`,
})
export class ImportDialogComponent {
  private readonly imports = inject(ImportsService);
  readonly open = input(false);
  readonly kind = input.required<ImportKind>();
  readonly title = input('Import from Excel');
  readonly closed = output<void>();
  readonly saved = output<number>();
  readonly busy = signal<'' | 'template' | 'check' | 'save'>('');
  readonly error = signal('');
  readonly file = signal<ImportFile | null>(null);
  readonly result = signal<ImportResult | null>(null);
  /** Save only after a check of this same file found no problems. */
  readonly canSave = signal(false);

  constructor() {
    effect(() => { if (this.open()) untracked(() => this.reset()); });
  }

  private reset(): void { this.file.set(null); this.result.set(null); this.error.set(''); this.canSave.set(false); }

  private message(error: unknown, fallback: string): string {
    return error instanceof ApiError ? (error.detail || error.message) : fallback;
  }

  async download(): Promise<void> {
    this.busy.set('template'); this.error.set('');
    try {
      const url = URL.createObjectURL(await this.imports.template(this.kind()));
      const a = document.createElement('a');
      a.href = url; a.download = `${this.kind()}-template.xlsx`;
      document.body.appendChild(a); a.click(); a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (error) { this.error.set(this.message(error, 'The template could not be downloaded.')); }
    finally { this.busy.set(''); }
  }

  async pick(picked: File | null): Promise<void> {
    this.reset();
    if (!picked) return;
    if (picked.size > MAX_BYTES) { this.error.set('The file is larger than 5 MB.'); return; }
    const bytes = new Uint8Array(await picked.arrayBuffer());
    let binary = '';
    for (let i = 0; i < bytes.length; i += 0x8000) binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
    this.file.set({ fileName: picked.name, content: btoa(binary) });
  }

  async check(): Promise<void> {
    const file = this.file();
    if (!file) return;
    this.busy.set('check'); this.error.set(''); this.result.set(null); this.canSave.set(false);
    try {
      const result = await this.imports.check(this.kind(), file);
      this.result.set(result);
      this.canSave.set(result.errors.length === 0 && result.rows > 0);
    } catch (error) { this.error.set(this.message(error, 'The file could not be checked.')); }
    finally { this.busy.set(''); }
  }

  async save(): Promise<void> {
    const file = this.file();
    if (!file || !this.canSave()) return;
    this.busy.set('save'); this.error.set('');
    try {
      const result = await this.imports.save(this.kind(), file);
      this.result.set(result);
      this.canSave.set(false);
      if (result.saved > 0) this.saved.emit(result.saved);
    } catch (error) { this.error.set(this.message(error, 'The file could not be saved.')); }
    finally { this.busy.set(''); }
  }
}
