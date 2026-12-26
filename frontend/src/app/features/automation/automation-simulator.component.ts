import { DecimalPipe, NgTemplateOutlet } from '@angular/common';
import { Component, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { ApiError, AutomationLogEntry, Customer, MonthlyReminderPreview, PaymentScenario, PaymentSimulation, ScenarioRun, SimulatedPaymentInput, SimulationState } from '../../api';
import { DialogService } from '../../shared/dialog.service';
import { IconComponent } from '../../shared/icon.component';
import { CustomersService } from '../customers/customers.service';
import { MessageTemplatesService } from '../messages/message-templates.service';
import { AutomationService } from './automation.service';

type Tab = 'random' | 'payment' | 'reminders' | 'real';
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
const STEP_LABELS: Record<string, string> = { received: 'Received', matched: 'Matched', posted: 'Posted', acknowledgement: 'Acknowledgement' };
const NOT_TEST = 'Real test runs are only allowed on test databases.';
const POLL_MS = 2000, POLL_FOR_MS = 120_000;

/** Now in EAT as 'yyyy-MM-ddTHH:mm' for a datetime-local input. */
const nowEat = () => new Date(Date.now() + 3 * 3600_000).toISOString().slice(0, 16);

/**
 * M26 automation simulator (Admin only). Random scenarios: 5 previews for random customers (exact, more, less, another way, no match).
 * Payment: rehearses intake, matching and the receipt with the real code and undoes it.
 * Reminders: who this month's run would queue. Real test run: only on allow-listed test databases; saves and really sends.
 */
@Component({
  selector: 'app-automation-simulator', host: { class: 'workspace-screen' },
  imports: [DecimalPipe, NgTemplateOutlet, ReactiveFormsModule, IconComponent, RouterLink],
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="settings" class="h-6 w-6 text-blue-700" />Automation simulator</h1>
      <div role="tablist" aria-label="Simulator views" class="flex gap-1 rounded-md bg-slate-100 p-1">
        @for (t of tabs(); track t.id) {
          <button type="button" role="tab" [attr.aria-selected]="tab() === t.id" class="rounded px-3 py-1 text-sm"
            [class]="tab() === t.id ? 'bg-white font-semibold text-blue-700 shadow-sm' : 'text-slate-600 hover:text-slate-900'" (click)="tab.set(t.id)">{{ t.label }}</button>
        }
      </div>
      <a routerLink="/automation-log" class="ml-auto text-sm text-blue-700 underline">Automation log</a>
    </header>

    <div class="mx-4 mb-4 flex min-h-0 flex-1 gap-3 overflow-hidden">
      @if (tab() === 'random') {
        <form class="flex w-80 shrink-0 flex-col gap-2 overflow-auto overscroll-contain rounded-md border border-slate-300 bg-white p-3" [formGroup]="randomForm" (ngSubmit)="runScenarios()" aria-label="Random scenarios">
          <p class="text-sm text-slate-700">Picks 5 random customers billed this year and rehearses a payment for each: exact, more, less, matched another way, and one that matches nobody. Nothing is saved or sent.</p>
          <label class="text-xs">Mode<select class="mt-1" formControlName="mode"><option value="paybill">Paybill</option><option value="buygoods">Buy Goods</option></select></label>
          <label class="flex items-center gap-2 text-sm"><input type="checkbox" class="h-4 w-4 shrink-0" formControlName="asIfAutoMatch" />As if auto matching were on</label>
          <label class="flex items-center gap-2 text-sm"><input type="checkbox" class="h-4 w-4 shrink-0" formControlName="asIfReceipts" />As if payment receipts were on</label>
          @if (scenarioError()) { <p role="alert" class="text-sm text-red-800">{{ scenarioError() }}</p> }
          <div class="mt-1"><button type="submit" class="primary" [disabled]="runningScenarios()">{{ runningScenarios() ? 'Running…' : 'Run 5 random' }}</button></div>
        </form>
      } @else if (tab() !== 'reminders') {
        <form class="flex w-80 shrink-0 flex-col gap-2 overflow-auto overscroll-contain rounded-md border border-slate-300 bg-white p-3" [formGroup]="form"
          (ngSubmit)="tab() === 'real' ? queueReal() : preview()" aria-label="Payment">
          @if (tab() === 'payment') {
            <label class="text-xs">Mode<select class="mt-1" formControlName="mode">
              <option value="">Company's own</option><option value="paybill">Paybill</option><option value="buygoods">Buy Goods</option></select></label>
          }
          <label class="text-xs">Fill from customer
            <input type="search" class="mt-1" [formControl]="customerSearch" placeholder="Account, name or phone" (input)="findCustomers()" /></label>
          @if (found().length) {
            <ul class="max-h-36 overflow-auto rounded border border-slate-200 text-xs">
              @for (c of found(); track c.id) {
                <li><button type="button" class="w-full px-2 py-1 text-left hover:bg-blue-50" (click)="fill(c)">{{ c.account }} · {{ c.name }} · {{ c.contact1 }}</button></li>
              }
            </ul>
          }
          <label class="text-xs">Amount (KSh)<input type="number" class="mt-1" min="1" step="0.01" formControlName="amount" /></label>
          <label class="text-xs">Phone<input class="mt-1" maxlength="20" formControlName="phone" placeholder="2547…" /></label>
          <label class="text-xs">Payer name<input class="mt-1" maxlength="100" formControlName="name" /></label>
          <label class="text-xs">Account typed (Paybill)<input class="mt-1" maxlength="50" formControlName="account" placeholder="System account no., ID no. …" /></label>
          <label class="text-xs">Paid at (EAT)<input type="datetime-local" class="mt-1" formControlName="paidAt" /></label>
          @if (tab() === 'payment') {
            <label class="flex items-center gap-2 text-sm"><input type="checkbox" class="h-4 w-4 shrink-0" formControlName="asIfAutoMatch" />As if auto matching were on</label>
            <label class="flex items-center gap-2 text-sm"><input type="checkbox" class="h-4 w-4 shrink-0" formControlName="asIfReceipts" />As if payment receipts were on</label>
          } @else {
            <p class="rounded bg-amber-50 px-2 py-1 text-xs text-amber-900">This saves a real payment and really sends the receipt SMS.</p>
          }
          @if (formError()) { <p role="alert" class="text-sm text-red-800">{{ formError() }}</p> }
          <div class="mt-1 flex flex-wrap gap-2">
            @if (tab() === 'payment') {
              <button type="submit" class="primary" [disabled]="busy()">{{ busy() ? 'Previewing…' : 'Preview' }}</button>
              <button type="button" class="secondary" [disabled]="pulling()" (click)="pull()">{{ pulling() ? 'Pulling…' : 'Pull now' }}</button>
            } @else {
              <button type="submit" class="confirm-button" [disabled]="busy()">{{ busy() ? 'Sending…' : 'Send test payment' }}</button>
            }
          </div>
          @if (pullMessage()) { <p role="status" class="text-xs text-slate-700">{{ pullMessage() }}</p> }
          @if (tab() === 'real') {
            <hr class="my-2 border-slate-200" />
            <button type="button" class="confirm-button" [disabled]="runningReminders()" (click)="runReminders()">{{ runningReminders() ? 'Running…' : 'Run reminders now' }}</button>
            @if (reminderMessage()) { <p role="status" class="text-xs text-slate-700">{{ reminderMessage() }}</p> }
          }
        </form>
      }

      <section class="flex min-h-0 min-w-0 flex-1 flex-col overflow-hidden rounded-md border border-slate-300 bg-white" aria-label="Result">
        <div class="min-h-0 flex-1 overflow-auto overscroll-contain p-3" tabindex="0">
          @switch (tab()) {
            @case ('random') {
              @if (scenarios(); as run) {
                <p class="mb-2 rounded bg-blue-50 px-3 py-2 text-sm font-semibold text-blue-900">Preview — nothing was saved or sent. {{ run.paybill ? 'Paybill' : 'Buy Goods' }}.</p>
                @if (run.note) { <p class="mb-2 text-sm text-amber-800">{{ run.note }}</p> }
                <table class="mb-4 w-full min-w-[900px] text-left text-sm">
                  <thead class="sticky top-0 bg-slate-50 text-xs text-slate-600"><tr><th class="px-2 py-1">Case</th><th class="px-2 py-1">Customer</th><th class="px-2 py-1 text-right">Paid</th>
                    <th class="px-2 py-1">Matched</th><th class="px-2 py-1">Month</th><th class="px-2 py-1 text-right">Owed before → after</th><th class="px-2 py-1">SMS</th></tr></thead>
                  <tbody>
                    @for (item of run.items; track $index; let i = $index) {
                      <tr class="cursor-pointer border-t border-slate-100 hover:bg-blue-50" [class.bg-blue-100]="selected() === i" tabindex="0" (click)="selected.set(i)" (keydown.enter)="selected.set(i)">
                        <td class="whitespace-nowrap px-2 py-1 font-semibold">{{ item.case }}</td>
                        <td class="px-2 py-1">{{ item.account ? item.account + ' · ' + item.name : 'Unknown payer' }}</td>
                        <td class="px-2 py-1 text-right tabular-nums">{{ item.input.amount | number: '1.2-2' }}</td>
                        <td class="px-2 py-1"><span class="mr-1 rounded-full px-2 py-0.5 text-xs" [class]="stateClass(matchStep(item).state)">{{ matchStep(item).state === 'done' ? 'yes' : 'no' }}</span>{{ matchStep(item).message }}</td>
                        <td class="whitespace-nowrap px-2 py-1">{{ item.result.posting ? month(item.result.posting.month) + ' ' + item.result.posting.year : '—' }}</td>
                        <td class="whitespace-nowrap px-2 py-1 text-right tabular-nums">{{ owedText(item) }}</td>
                        <td class="px-2 py-1">{{ smsText(item) }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
                @if (run.items[selected()]; as item) {
                  <h2 class="mb-2 text-sm font-semibold">{{ item.case }}: details</h2>
                  <ng-container *ngTemplateOutlet="detail; context: { $implicit: item.result }" />
                }
              } @else if (runningScenarios()) { <p class="text-sm text-slate-600">Rehearsing 5 payments…</p> }
              @else { <p class="text-sm text-slate-600">Choose Paybill or Buy Goods and press Run 5 random.</p> }
            }
            @case ('payment') {
              @if (result(); as r) {
                <p class="mb-3 rounded bg-blue-50 px-3 py-2 text-sm font-semibold text-blue-900">Preview — nothing was saved or sent.</p>
                <ng-container *ngTemplateOutlet="detail; context: { $implicit: r }" />
              } @else { <p class="text-sm text-slate-600">Enter a payment and press Preview to see what the automatic jobs would do with it.</p> }
            }
            @case ('reminders') {
              <div class="mb-3 flex flex-wrap items-end gap-2">
                <label class="w-72 text-xs">Template<select class="mt-1" [formControl]="template" (change)="loadReminders()">
                  <option [value]="0">Saved template</option>
                  @for (t of templates(); track t.id) { <option [value]="t.id">{{ t.title }}</option> }
                </select></label>
                <button type="button" class="secondary" [disabled]="loadingReminders()" (click)="loadReminders()">Refresh</button>
              </div>
              @if (remindersError()) { <p role="alert" class="text-sm text-red-800">{{ remindersError() }}</p> }
              @if (reminders(); as p) {
                <p class="mb-2 rounded bg-blue-50 px-3 py-2 text-sm font-semibold text-blue-900">Preview — nothing was saved or sent.</p>
                @if (!p.enabled) { <p class="mb-2 text-sm text-amber-800">Monthly reminders are off — this is what would be sent if switched on</p> }
                @if (p.blockedReason) { <p class="mb-2 text-sm text-red-800">{{ p.blockedReason }}</p> }
                <p class="mb-2 text-sm">{{ p.templateTitle || 'No template' }} · owing {{ p.owing }} · would be sent {{ p.eligible }} · skipped {{ p.skipped }}</p>
                @if (p.skipReasons.length) {
                  <ul class="mb-3 text-sm">@for (s of p.skipReasons; track s.reason) { <li>{{ s.count }} × {{ s.reason }}</li> }</ul>
                }
                <table class="w-full text-left text-sm">
                  <thead class="sticky top-0 bg-slate-50"><tr><th class="px-2 py-1">Account</th><th class="px-2 py-1">Name</th><th class="px-2 py-1">Number</th><th class="px-2 py-1 text-right">Balance</th><th class="px-2 py-1">Message</th></tr></thead>
                  <tbody>
                    @for (row of p.rows; track $index) {
                      <tr class="border-t border-slate-100" [class.text-slate-400]="!row.eligible">
                        <td class="px-2 py-1">{{ row.account }}</td><td class="px-2 py-1">{{ row.name }}</td><td class="px-2 py-1">{{ row.mobile || '—' }}</td>
                        <td class="px-2 py-1 text-right tabular-nums">{{ row.balance === null ? '—' : (row.balance | number: '1.2-2') }}</td>
                        <td class="px-2 py-1">{{ row.eligible ? row.message : row.reason }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
                @if (p.rows.length < p.eligible + p.skipped) { <p class="mt-2 text-xs text-slate-600">Showing the first {{ p.rows.length }}.</p> }
              } @else if (loadingReminders()) { <p class="text-sm text-slate-600">Loading…</p> }
            }
            @case ('real') {
              @if (realId(); as id) {
                <p class="mb-2 text-sm">Test payment <strong>{{ id }}</strong> sent in. Log lines as they arrive{{ polling() ? '…' : ':' }}</p>
                <ul class="mb-3 text-sm">@for (l of realLog(); track l.id) { <li><span class="text-slate-500">{{ l.kind }} · {{ l.status }}</span> {{ l.message }}</li> }</ul>
                <p class="text-sm">Remove it with Reverse on <a routerLink="/customers/billing/payments" class="text-blue-700 underline">Billing › Payments</a>
                  (an unmatched one: Delete on <a routerLink="/mpesa/payments" class="text-blue-700 underline">M-Pesa › Payments</a>).</p>
              } @else { <p class="text-sm text-slate-600">A test payment goes through the real path: saved, matched, receipted and logged.</p> }
            }
          }
        </div>
      </section>
    </div>
    <ng-template #detail let-r>
        <p class="mb-2 text-xs text-slate-600">{{ r.paybill ? 'Paybill' : 'Buy Goods' }} · simulated code {{ r.transactionId }}</p>
        <ol class="mb-4 flex flex-col gap-2">
          @for (s of r.steps; track s.key; let i = $index) {
            <li class="flex items-start gap-3 rounded border border-slate-200 px-3 py-2">
              <span class="w-5 shrink-0 text-sm font-semibold text-slate-500">{{ i + 1 }}</span>
              <span class="w-36 shrink-0 text-sm font-semibold">{{ label(s.key) }}</span>
              <span class="shrink-0 rounded-full px-2 py-0.5 text-xs" [class]="stateClass(s.state)">{{ s.state }}</span>
              <span class="min-w-0 text-sm">{{ s.message || '—' }}</span>
            </li>
          }
        </ol>
        @if (r.candidates.length) {
          <h2 class="mb-1 text-sm font-semibold">Candidates</h2>
          <ul class="mb-4 text-sm">@for (c of r.candidates; track c.account) { <li>{{ c.account }} · {{ c.name }}</li> }</ul>
        }
        @if (r.posting; as p) {
          <h2 class="mb-1 text-sm font-semibold">Posting</h2>
          <p class="mb-4 text-sm">{{ p.account }} {{ p.name }}: KSh {{ p.amount | number: '1.2-2' }} for {{ month(p.month) }} {{ p.year }} ·
            owed before {{ p.owedBefore === null ? '—' : (p.owedBefore | number: '1.2-2') }}, after {{ p.owedAfter === null ? '—' : (p.owedAfter | number: '1.2-2') }}</p>
        }
        @if (r.receipts.length) {
          <h2 class="mb-1 text-sm font-semibold">SMS</h2>
          @for (m of r.receipts; track $index) {
            <div class="mb-2 rounded border border-slate-200 px-3 py-2 text-sm">
              <p class="text-xs text-slate-600">{{ m.kind === 'thanks' ? 'Thank-you message' : 'Receipt' }} · {{ m.phone || 'no number' }} · {{ m.status === 'pending' ? 'would be sent' : 'not sent: ' + (m.error || '') }}</p>
              <p class="whitespace-pre-wrap">{{ m.message }}</p>
            </div>
          }
        }
        <h2 class="mb-1 mt-2 text-sm font-semibold">Automation log lines</h2>
        <ul class="text-sm">@for (l of r.log; track $index) { <li><span class="text-slate-500">{{ l.kind }} · {{ l.status }}</span> {{ l.message }}</li> }</ul>
    </ng-template>`
})
export class AutomationSimulatorComponent implements OnInit, OnDestroy {
  private readonly automation = inject(AutomationService);
  private readonly customers = inject(CustomersService);
  private readonly templatesApi = inject(MessageTemplatesService);
  private readonly dialogs = inject(DialogService);
  readonly tab = signal<Tab>('random');
  readonly realAllowed = signal(false);
  readonly tabs = () => [{ id: 'random' as Tab, label: 'Random scenarios' }, { id: 'payment' as Tab, label: 'Payment' }, { id: 'reminders' as Tab, label: 'Reminders' },
    ...(this.realAllowed() ? [{ id: 'real' as Tab, label: 'Real test run' }] : [])];
  readonly form = new FormGroup({
    mode: new FormControl('', { nonNullable: true }),
    amount: new FormControl<number | null>(100, { validators: [Validators.required, Validators.min(0.01)] }),
    phone: new FormControl('', { nonNullable: true }), name: new FormControl('', { nonNullable: true }),
    account: new FormControl('', { nonNullable: true }), paidAt: new FormControl(nowEat(), { nonNullable: true }),
    asIfAutoMatch: new FormControl(false, { nonNullable: true }), asIfReceipts: new FormControl(false, { nonNullable: true })
  });
  readonly randomForm = new FormGroup({
    mode: new FormControl<'paybill' | 'buygoods'>('paybill', { nonNullable: true }),
    asIfAutoMatch: new FormControl(true, { nonNullable: true }), asIfReceipts: new FormControl(true, { nonNullable: true })
  });
  readonly scenarios = signal<ScenarioRun | null>(null);
  readonly selected = signal(0);
  readonly runningScenarios = signal(false);
  readonly scenarioError = signal('');
  readonly customerSearch = new FormControl('', { nonNullable: true });
  readonly template = new FormControl('0', { nonNullable: true });
  readonly found = signal<Customer[]>([]);
  readonly result = signal<PaymentSimulation | null>(null);
  readonly busy = signal(false);
  readonly formError = signal('');
  readonly pulling = signal(false);
  readonly pullMessage = signal('');
  readonly templates = signal<{ id: number; title: string }[]>([]);
  readonly reminders = signal<MonthlyReminderPreview | null>(null);
  readonly loadingReminders = signal(false);
  readonly remindersError = signal('');
  readonly realId = signal<string | null>(null);
  readonly realLog = signal<AutomationLogEntry[]>([]);
  readonly polling = signal(false);
  readonly runningReminders = signal(false);
  readonly reminderMessage = signal('');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;
  private pollTimer: ReturnType<typeof setTimeout> | undefined;

  async ngOnInit(): Promise<void> {
    try { this.realAllowed.set((await this.automation.realRunStatus()).allowed); } catch { this.realAllowed.set(false); }
    try { this.templates.set((await this.templatesApi.list('', 0, 100)).items.map(t => ({ id: t.id, title: t.title }))); } catch { /* the saved template still works */ }
    void this.loadReminders();
  }
  ngOnDestroy(): void { clearTimeout(this.searchTimer); clearTimeout(this.pollTimer); }

  label(key: string): string { return STEP_LABELS[key] ?? key; }
  month(m: number): string { return MONTHS[m - 1] ?? String(m); }
  stateClass(state: SimulationState): string {
    return state === 'done' ? 'bg-emerald-100 text-emerald-800' : state === 'failed' ? 'bg-red-100 text-red-800'
      : state === 'skipped' ? 'bg-amber-100 text-amber-900' : 'bg-slate-100 text-slate-600';
  }

  matchStep(item: PaymentScenario): { state: SimulationState; message: string } {
    return item.result.steps.find(s => s.key === 'matched') ?? { state: 'not-reached', message: '' };
  }
  owedText(item: PaymentScenario): string {
    const p = item.result.posting, n = (v: number | null) => v === null ? '—' : v.toLocaleString('en-KE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    return p ? n(p.owedBefore) + ' → ' + n(p.owedAfter) : item.owed === null ? '—' : n(item.owed) + ' (not posted)';
  }
  smsText(item: PaymentScenario): string {
    const m = item.result.receipts[0];
    return !m ? 'none' : m.status === 'pending' ? (m.kind === 'thanks' ? 'Thank-you' : 'Receipt') + ' to ' + (m.phone || '—') : 'not sent: ' + (m.error || '');
  }
  async runScenarios(): Promise<void> {
    this.runningScenarios.set(true); this.scenarioError.set('');
    try { this.scenarios.set(await this.automation.previewScenarios(this.randomForm.getRawValue())); this.selected.set(0); }
    catch (e) { this.scenarioError.set(this.failure(e, 'The scenarios could not be run.')); }
    finally { this.runningScenarios.set(false); }
  }

  findCustomers(): void {
    clearTimeout(this.searchTimer);
    const q = this.customerSearch.value.trim();
    if (q.length < 2) { this.found.set([]); return; }
    this.searchTimer = setTimeout(async () => {
      try { this.found.set((await this.customers.list(q, '', null, '', 0, 8)).items); } catch { this.found.set([]); }
    }, 300);
  }
  fill(c: Customer): void {
    const phone = (c.contact1 || '').trim();
    this.form.patchValue({ phone: phone.startsWith('0') ? '254' + phone.slice(1) : phone, name: c.mpesaName || c.name, account: c.systemAccountNo || c.idNo || '' });
    this.found.set([]); this.customerSearch.setValue('');
  }

  private input(real: boolean): SimulatedPaymentInput | null {
    const v = this.form.getRawValue();
    if (!v.amount || v.amount <= 0) { this.formError.set('Amount must be more than 0.'); return null; }
    const blank = (s: string) => s.trim() || null;
    return {
      mode: real || !v.mode ? null : v.mode as 'paybill' | 'buygoods', amount: v.amount, phone: blank(v.phone), name: blank(v.name),
      account: blank(v.account), paidAtEat: v.paidAt ? v.paidAt + ':00' : null, asIfAutoMatch: !real && v.asIfAutoMatch, asIfReceipts: !real && v.asIfReceipts
    };
  }
  private failure(e: unknown, fallback: string): string {
    if (e instanceof ApiError) return e.status === 403 && this.tab() === 'real' ? NOT_TEST : e.detail || e.message;
    return fallback;
  }

  async preview(): Promise<void> {
    const input = this.input(false); if (!input) return;
    this.busy.set(true); this.formError.set('');
    try { this.result.set(await this.automation.previewPayment(input)); }
    catch (e) { this.formError.set(this.failure(e, 'The preview could not be made.')); }
    finally { this.busy.set(false); }
  }
  async pull(): Promise<void> {
    this.pulling.set(true); this.pullMessage.set('');
    try { const r = await this.automation.pullNow(); this.pullMessage.set(`Pull requested: ${r.fetched} new payment${r.fetched === 1 ? '' : 's'}.`); }
    catch (e) { this.pullMessage.set(this.failure(e, 'The pull could not be run.')); }
    finally { this.pulling.set(false); }
  }
  async loadReminders(): Promise<void> {
    this.loadingReminders.set(true); this.remindersError.set('');
    try { this.reminders.set(await this.automation.previewReminders(Number(this.template.value) || null)); }
    catch (e) { this.remindersError.set(this.failure(e, 'The reminder preview could not be loaded.')); }
    finally { this.loadingReminders.set(false); }
  }

  async queueReal(): Promise<void> {
    const input = this.input(true); if (!input) return;
    this.busy.set(true); this.formError.set('');
    try {
      const queued = await this.automation.queueTestPayment(input);
      clearTimeout(this.pollTimer);
      this.realId.set(queued.transactionId); this.realLog.set([]);
      this.poll(queued.transactionId, Date.now());
    } catch (e) { this.formError.set(this.failure(e, 'The test payment could not be sent.')); }
    finally { this.busy.set(false); }
  }
  private poll(id: string, started: number): void {
    this.polling.set(true);
    this.pollTimer = setTimeout(async () => {
      try {
        const day = nowEat().slice(0, 10);
        const page = await this.automation.log({ from: day, to: day, kind: '', search: id, skip: 0, take: 50 });
        this.realLog.set([...page.items].sort((a, b) => a.id - b.id));
      } catch { /* keep polling */ }
      if (this.realId() === id && Date.now() - started < POLL_FOR_MS) this.poll(id, started); else this.polling.set(false);
    }, POLL_MS);
  }
  async runReminders(): Promise<void> {
    const owing = this.reminders()?.owing;
    const ok = await this.dialogs.confirm('Run reminders now',
      `This really sends this month's balance reminder SMS${owing === undefined ? '' : ` to up to ${owing} customer${owing === 1 ? '' : 's'} who owe`} in this test database. Continue?`,
      'Send reminders', 'Cancel');
    if (!ok) return;
    this.runningReminders.set(true); this.reminderMessage.set('');
    try { this.reminderMessage.set((await this.automation.runRemindersNow()).message); }
    catch (e) { this.reminderMessage.set(this.failure(e, 'The reminders could not be run.')); }
    finally { this.runningReminders.set(false); }
  }
}
