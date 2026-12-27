import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ApiError } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { BulkMatchResult, BulkMatchRow, MpesaService, PaymentFilter } from './mpesa.service';

const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

/**
 * M28 "Match several" (desktop MatchPayments: Find Matching, then Update Matched). Works whether automatic matching is on or off.
 * Only payments with exactly one matching customer can be ticked; the server re-checks each one when posting.
 */
@Component({
  selector: 'app-mpesa-bulk-match-dialog', imports: [DialogComponent, DatePipe, DecimalPipe],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="close()" title="Match several M-Pesa payments"
      description="Unmatched payments in the dates and search on the screen. Only payments with exactly one matching customer can be ticked.">
      <div class="flex min-h-0 flex-col gap-3">
        <div class="flex flex-wrap items-end gap-2">
          <label class="w-56 text-xs text-slate-600">Post to
            <select class="mt-1" [value]="month() ?? ''" (change)="setMonth($any($event.target).value)" [disabled]="busy()">
              <option value="">First unpaid month</option>
              @for (m of months; track m; let i = $index) { <option [value]="i + 1">{{ m }}</option> }
            </select>
          </label>
          <button type="button" class="primary" [disabled]="busy()" (click)="find()">{{ finding() ? 'Finding…' : rows().length ? 'Find again' : 'Find matches' }}</button>
          @if (rows().length) { <span class="ml-auto text-sm" role="status">{{ readyCount() }} of {{ rows().length }} can be matched</span> }
        </div>
        @if (result(); as r) {
          <div class="rounded-md bg-slate-50 p-3 text-sm" role="status">
            <p class="font-semibold">Matched {{ r.matched }} · Skipped {{ r.skipped.length }}</p>
            @if (r.skipped.length) {
              <ul class="mt-1 max-h-24 overflow-auto text-xs text-slate-700">@for (s of r.skipped; track s.id) { <li>{{ s.transactionNumber }}: {{ s.reason }}</li> }</ul>
            }
            @if (r.receipts; as rc) {
              <p class="mt-1">Sending {{ rc.sending }} payment receipt{{ rc.sending === 1 ? '' : 's' }}@if (rc.notSent.length) { · {{ rc.notSent.length }} not sent }</p>
              @if (rc.notSent.length) {
                <ul class="mt-1 max-h-20 overflow-auto text-xs text-amber-900">@for (s of rc.notSent; track s.id) { <li>{{ s.transactionNumber }}: {{ s.reason }}</li> }</ul>
              }
            }
          </div>
        }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
        <div class="max-h-[50vh] min-h-0 overflow-auto rounded-md border border-slate-200">
          <table class="w-full text-sm">
            <thead class="sticky top-0 bg-slate-100 text-left">
              <tr>
                <th class="w-8 px-2 py-2"><input type="checkbox" class="h-4 w-4" aria-label="Tick all that can be matched" [checked]="allTicked()" [disabled]="busy() || !readyCount()" (change)="tickAll($any($event.target).checked)" /></th>
                <th class="px-2 py-2">Received</th><th class="px-2 py-2">Trx</th><th class="px-2 py-2">Payer</th><th class="px-2 py-2 text-right">Amount</th>
                <th class="px-2 py-2">Customer</th><th class="px-2 py-2">Month</th><th class="px-2 py-2">Status</th>
              </tr>
            </thead>
            <tbody>
              @for (r of rows(); track r.id) {
                <tr class="border-t border-slate-100" [class.text-slate-400]="!r.ready">
                  <td class="px-2 py-1.5"><input type="checkbox" class="h-4 w-4" [attr.aria-label]="'Tick ' + r.transactionNumber" [checked]="ticked().has(r.id)" [disabled]="!r.ready || busy()" (change)="tick(r.id, $any($event.target).checked)" /></td>
                  <td class="px-2 py-1.5 whitespace-nowrap">{{ r.entryDate ? (r.entryDate | date: 'dd MMM') : '-' }}</td>
                  <td class="px-2 py-1.5 font-mono text-xs">{{ r.transactionNumber }}</td>
                  <td class="px-2 py-1.5">{{ r.payer || '-' }}<span class="block text-xs text-slate-500">{{ r.tel || '' }}</span></td>
                  <td class="px-2 py-1.5 text-right tabular-nums">{{ r.amount === null ? '-' : (r.amount | number: '1.2-2') }}</td>
                  <td class="px-2 py-1.5">{{ r.account ? r.account + ' · ' + r.customerName : '-' }}</td>
                  <td class="px-2 py-1.5 whitespace-nowrap">{{ r.month ? monthName(r.month) + ' ' + r.year : '-' }}</td>
                  <td class="px-2 py-1.5"><span class="rounded-full px-2 py-0.5 text-xs" [class]="r.ready ? 'bg-green-50 text-green-700' : 'bg-amber-50 text-amber-800'">{{ r.ready ? 'Match ' + r.reason : r.reason }}</span></td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="px-3 py-6 text-center text-slate-500">{{ finding() ? 'Finding matches…' : searched() ? 'No unmatched payments in these dates.' : 'Choose where to post, then Find matches.' }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
      <div dialog-actions>
        <span class="mr-auto text-sm tabular-nums">{{ ticked().size }} ticked · KES {{ tickedTotal() | number: '1.2-2' }}</span>
        <button type="button" class="primary" [disabled]="busy() || !ticked().size" (click)="post()">{{ posting() ? 'Posting…' : 'Post ticked' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Close</button>
      </div>
    </app-dialog>`
})
export class MpesaBulkMatchDialogComponent {
  private readonly mpesa = inject(MpesaService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly filter = input<PaymentFilter | null>(null);
  readonly closed = output<boolean>();
  readonly months = MONTHS;
  readonly month = signal<number | null>(null);
  readonly rows = signal<BulkMatchRow[]>([]);
  readonly ticked = signal<Set<number>>(new Set());
  readonly finding = signal(false);
  readonly posting = signal(false);
  readonly searched = signal(false);
  readonly error = signal('');
  readonly result = signal<BulkMatchResult | null>(null);
  private changed = false;
  readonly busy = computed(() => this.finding() || this.posting());
  readonly readyCount = computed(() => this.rows().filter(r => r.ready).length);
  readonly allTicked = computed(() => this.readyCount() > 0 && this.ticked().size === this.readyCount());
  readonly tickedTotal = computed(() => this.rows().filter(r => this.ticked().has(r.id)).reduce((s, r) => s + (r.amount ?? 0), 0));

  constructor() {
    effect(() => {
      if (this.open()) untracked(() => {
        this.rows.set([]); this.ticked.set(new Set()); this.result.set(null); this.error.set(''); this.searched.set(false); this.changed = false;
      });
    });
  }

  monthName(m: number): string { return MONTHS[m - 1] ?? ''; }

  setMonth(v: string): void { this.month.set(v ? Number(v) : null); this.rows.set([]); this.ticked.set(new Set()); this.searched.set(false); }

  tick(id: number, on: boolean): void {
    const next = new Set(this.ticked()); if (on) next.add(id); else next.delete(id); this.ticked.set(next);
  }

  tickAll(on: boolean): void { this.ticked.set(on ? new Set(this.rows().filter(r => r.ready).map(r => r.id)) : new Set()); }

  async find(): Promise<void> {
    const f = this.filter();
    this.finding.set(true); this.error.set(''); this.result.set(null);
    try {
      const rows = await this.mpesa.bulkPreview({ from: f?.from || null, to: f?.to || null, search: f?.search.trim() || null, month: this.month() });
      this.rows.set(rows); this.ticked.set(new Set(rows.filter(r => r.ready).map(r => r.id))); this.searched.set(true);
    } catch (e) { this.error.set(e instanceof ApiError ? (e.detail || e.message) : 'Matches could not be found. Try again.'); }
    finally { this.finding.set(false); }
  }

  async post(): Promise<void> {
    const chosen = this.rows().filter(r => r.ready && this.ticked().has(r.id) && r.account && r.amount !== null);
    if (!chosen.length) return;
    if (!await this.dialogs.confirm('Post M-Pesa payments?', `Post ${chosen.length} M-Pesa payment${chosen.length === 1 ? '' : 's'} to billing? Each payment gets one receipt SMS if receipts are on.`, 'Post', 'Cancel')) return;
    this.posting.set(true); this.error.set('');
    try {
      const result = await this.mpesa.bulkMatch(chosen.map(r => ({ id: r.id, account: r.account!, month: this.month(), expectedTransactionNumber: r.transactionNumber, expectedAmount: r.amount!, expectedMatchRevision: r.matchRevision })));
      this.result.set(result); this.changed ||= result.matched > 0;
      const skipped = new Set(result.skipped.map(s => s.id));
      // Posted rows leave the list; skipped ones stay, unticked, so the reason can be read and they can be matched by hand.
      this.rows.update(rows => rows.filter(r => !chosen.some(c => c.id === r.id) || skipped.has(r.id)).map(r => skipped.has(r.id) ? { ...r, ready: false, reason: result.skipped.find(s => s.id === r.id)!.reason } : r));
      this.ticked.set(new Set());
    } catch (e) { this.error.set(e instanceof ApiError ? (e.detail || e.message) : 'Posting failed. Refresh the list and check what was matched.'); }
    finally { this.posting.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(this.changed); }
}
