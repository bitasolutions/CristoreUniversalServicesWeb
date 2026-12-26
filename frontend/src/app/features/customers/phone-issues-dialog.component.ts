import { Component, computed, effect, inject, input, output, signal, untracked } from '@angular/core';
import { ApiError, PhoneConvertResult, PhoneIssue, PhoneIssueCustomer } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { CustomersService } from './customers.service';
import { phoneKey } from './phone';

const KINDS: Record<PhoneIssue['kind'], string> = { shared: 'Shared', 'same-twice': 'Entered twice', format: 'Not in 07 form' };

/**
 * M28 "Phone numbers to fix": numbers on more than one customer, the same number twice on one customer, and numbers not saved
 * as 0 + 9 digits. Each customer opens the normal edit dialog. Admins can convert readable numbers to 07 form.
 */
@Component({
  selector: 'app-phone-issues-dialog', imports: [DialogComponent],
  template: `
    <app-dialog [open]="open()" [wide]="true" [busy]="busy()" (dismissed)="closed.emit()" title="Phone numbers to fix"
      description="A number belongs to one customer, and a customer's two numbers must differ. Numbers are saved as 10 digits starting with 0.">
      <div class="flex min-h-0 flex-col gap-3">
        <div class="flex flex-wrap items-center gap-2 text-sm">
          <span role="status">{{ loading() ? 'Loading…' : summary() }}</span>
          @if (isAdmin() && convertible() > 0) {
            <button type="button" class="primary ml-auto" [disabled]="busy()" (click)="convert()">{{ busy() ? 'Converting…' : 'Convert to 07 form' }}</button>
          }
        </div>
        @if (result(); as r) {
          <div class="rounded-md bg-slate-50 p-3 text-sm" role="status">
            <p class="font-semibold">Converted {{ r.converted }} · Skipped {{ r.skipped.length }}</p>
            @if (r.skipped.length) {
              <ul class="mt-1 max-h-24 overflow-auto text-xs text-slate-700">@for (s of r.skipped; track s.id + s.number) { <li>{{ s.account }} · {{ s.number }}: {{ s.reason }}</li> }</ul>
            }
          </div>
        }
        @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
        <div class="max-h-[55vh] min-h-0 overflow-auto rounded-md border border-slate-200">
          <table class="w-full text-sm">
            <thead class="sticky top-0 bg-slate-100 text-left"><tr><th class="px-3 py-2">Number</th><th class="px-3 py-2">Problem</th><th class="px-3 py-2">Customers</th></tr></thead>
            <tbody>
              @for (i of issues(); track i.kind + i.number + i.customers[0].id) {
                <tr class="border-t border-slate-100 align-top">
                  <td class="px-3 py-2 font-mono">{{ i.number }}</td>
                  <td class="px-3 py-2"><span class="rounded-full px-2 py-0.5 text-xs" [class]="i.kind === 'format' ? 'bg-slate-100 text-slate-700' : 'bg-amber-50 text-amber-800'">{{ kindLabel(i.kind) }}</span></td>
                  <td class="px-3 py-2">
                    @for (c of i.customers; track c.id) {
                      <button type="button" class="block text-left text-blue-700 hover:underline" (click)="edit.emit(c)" [attr.aria-label]="'Edit customer ' + c.account">{{ c.account }} · {{ c.name }}</button>
                    }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="3" class="px-3 py-6 text-center text-slate-500">{{ loading() ? 'Loading…' : 'No phone numbers to fix.' }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
      <div dialog-actions>
        <button type="button" class="secondary" [disabled]="busy() || loading()" (click)="load()">Refresh</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="closed.emit()">Close</button>
      </div>
    </app-dialog>`
})
export class PhoneIssuesDialogComponent {
  private readonly customers = inject(CustomersService);
  private readonly dialogs = inject(DialogService);
  readonly open = input(false);
  readonly isAdmin = input(false);
  readonly closed = output<void>();
  readonly edit = output<PhoneIssueCustomer>();
  readonly issues = signal<PhoneIssue[]>([]);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly result = signal<PhoneConvertResult | null>(null);
  /** Numbers not in 07 form that can be read as a customer number (e.g. 712345678). */
  readonly convertible = computed(() => this.issues().filter(i => i.kind === 'format' && phoneKey(i.number) !== null).length);
  readonly summary = computed(() => {
    const all = this.issues(); const count = (k: PhoneIssue['kind']) => all.filter(i => i.kind === k).length;
    return all.length ? `${count('shared')} shared · ${count('same-twice')} entered twice · ${count('format')} not in 07 form` : 'Nothing to fix.';
  });

  constructor() {
    effect(() => { if (this.open()) untracked(() => { this.result.set(null); void this.load(); }); });
  }

  kindLabel(kind: PhoneIssue['kind']): string { return KINDS[kind]; }

  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try { this.issues.set(await this.customers.phoneIssues()); }
    catch (e) { this.error.set(e instanceof ApiError ? e.message : 'The list could not be loaded. Try again.'); }
    finally { this.loading.set(false); }
  }

  async convert(): Promise<void> {
    if (!await this.dialogs.confirm('Convert to 07 form?', `Up to ${this.convertible()} numbers will be saved as 10 digits starting with 0. A number whose 07 form already belongs to another customer is skipped.`, 'Convert', 'Cancel')) return;
    this.busy.set(true); this.error.set('');
    try { this.result.set(await this.customers.convertPhones()); await this.load(); }
    catch (e) { this.error.set(e instanceof ApiError ? e.message : 'Converting failed. Try again.'); }
    finally { this.busy.set(false); }
  }
}
