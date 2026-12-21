import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { PdfPreviewDialogComponent } from '../../shared/pdf/pdf-preview-dialog.component';
import { PdfRendererService, RenderedPdf } from '../../shared/pdf/pdf-renderer.service';
import { monthEditPdf } from './billing-pdf';
import { BillingService, effectLabel, MONTH_NAMES, RegularMonthEdit } from './billing.service';

/** M13 one month change (audit): before → after, the money side, who, when, why, and every value it changed. Read only; printable. */
@Component({
  selector: 'app-month-edit-view-dialog', imports: [DialogComponent, DecimalPipe, DatePipe, PdfPreviewDialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" [wide]="true" (dismissed)="closed.emit()" [title]="edit() ? 'Month change ' + edit()!.number : 'Month change'"
      [description]="edit() ? edit()!.name + ' · ' + edit()!.account : ''">
      @if (edit(); as e) {
        <dl class="grid grid-cols-2 gap-2 rounded-md border border-slate-200 bg-slate-50 p-3 text-sm sm:grid-cols-3">
          <div><dt class="text-xs text-slate-500">Month</dt><dd class="font-semibold">{{ monthNames[e.month - 1] }} {{ e.year }}</dd></div>
          <div><dt class="text-xs text-slate-500">Changed</dt><dd class="tabular-nums"><strong>{{ e.before | number: '1.0-0' }}</strong> → <strong>{{ e.after | number: '1.0-0' }}</strong></dd></div>
          <div><dt class="text-xs text-slate-500">{{ e.after > e.before ? 'Received' : 'Corrected' }}</dt>
            <dd class="font-semibold tabular-nums" [class.text-green-800]="e.after > e.before" [class.text-amber-800]="e.after < e.before">{{ (e.after - e.before) | number: '1.0-0' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Date</dt><dd>{{ e.date | date: 'dd MMM yyyy' }}</dd></div>
          <div><dt class="text-xs text-slate-500">Mode</dt><dd>{{ e.mode }}@if (e.reference) { · {{ e.reference }}}</dd></div>
          <div><dt class="text-xs text-slate-500">Account</dt><dd>{{ e.accountName }}</dd></div>
          <div><dt class="text-xs text-slate-500">Changed by</dt><dd>{{ e.username }}</dd></div>
          <div class="col-span-2"><dt class="text-xs text-slate-500">Recorded</dt><dd>{{ e.recordedUtc + 'Z' | date: 'dd MMM yyyy, HH:mm' : '+0300' }} EAT</dd></div>
        </dl>
        <p class="mt-2 text-sm"><span class="text-slate-500">Reason:</span> {{ e.reason }}</p>
        <h3 class="mt-3 text-sm font-semibold">What was updated</h3>
        <div class="mt-1 max-h-64 overflow-auto rounded-md border border-slate-300">
          <table class="w-full min-w-[560px] border-collapse text-sm">
            <thead class="sticky top-0 bg-slate-100 text-left text-xs font-semibold text-slate-600">
              <tr><th scope="col" class="px-3 py-2">Record</th><th scope="col" class="w-20 px-3 py-2">Row</th>
                <th scope="col" class="w-28 px-3 py-2 text-right">Before</th><th scope="col" class="w-28 px-3 py-2 text-right">After</th></tr>
            </thead>
            <tbody>
              @for (x of e.effects; track $index) {
                <tr class="border-t border-slate-100">
                  <td class="px-3 py-1.5">{{ label(x) }}</td><td class="px-3 py-1.5 tabular-nums">#{{ x.rowId }}</td>
                  <td class="px-3 py-1.5 text-right tabular-nums">{{ x.before === null ? '-' : (x.before | number: '1.2-2') }}</td>
                  <td class="px-3 py-1.5 text-right tabular-nums">{{ x.after === null ? '-' : (x.after | number: '1.2-2') }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else if (busy()) { <p class="p-6 text-center text-sm text-slate-500" role="status">Loading…</p> }
      @if (error()) { <p role="alert" class="error-notice mt-3">{{ error() }}</p> }
      <div dialog-actions>
        @if (edit()) { <button type="button" class="secondary" [disabled]="busy() || printing()" (click)="print()">{{ printing() ? 'Preparing…' : 'Print' }}</button> }
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="closed.emit()" data-dialog-initial-focus>Close</button>
      </div>
    </app-dialog>
    <app-pdf-preview-dialog [pdf]="pdf()" [title]="'Month change ' + (edit()?.number ?? '')" (closed)="pdf.set(null)" />`
})
export class MonthEditViewDialogComponent {
  private readonly billing = inject(BillingService);
  private readonly renderer = inject(PdfRendererService);
  readonly open = input(false);
  readonly editId = input<number | null>(null);
  readonly closed = output<void>();
  readonly monthNames = MONTH_NAMES;
  readonly label = effectLabel;
  readonly edit = signal<RegularMonthEdit | null>(null);
  readonly busy = signal(false);
  readonly printing = signal(false);
  readonly error = signal('');
  readonly pdf = signal<RenderedPdf | null>(null);

  constructor() {
    effect(() => { if (this.open()) { const id = this.editId(); untracked(() => void this.load(id)); } });
  }

  private async load(id: number | null): Promise<void> {
    this.edit.set(null); this.error.set(''); this.pdf.set(null);
    if (id === null) return;
    this.busy.set(true);
    try { this.edit.set(await this.billing.monthEdit(id)); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The change could not be loaded.'); }
    finally { this.busy.set(false); }
  }

  async print(): Promise<void> {
    const e = this.edit(); if (!e || this.printing()) return;
    this.printing.set(true); this.error.set('');
    try { this.pdf.set(await this.renderer.renderDocument(monthEditPdf(await this.billing.printHeader(), e))); }
    catch (error) { this.error.set(error instanceof ApiError ? error.message : 'The PDF could not be created.'); }
    finally { this.printing.set(false); }
  }
}
