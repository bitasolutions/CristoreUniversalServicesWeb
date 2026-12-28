import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subscription } from 'rxjs';
import { ApiError, Customer, Estate, MessageTemplate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { businessYear } from '../../core/business-time';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { IconComponent } from '../../shared/icon.component';
import { BillingService } from '../billing/billing.service';
import { StatementExcelService } from '../billing/statement-excel.service';
import { excelMoney, excelText } from '../billing/statement-workbook';
import { ClientQuickEditComponent } from './client-quick-edit.component';
import { MessageTemplatesService } from './message-templates.service';
import { ReminderBatch, ReminderCustomer, ReminderItem, ReminderCustomers, ReminderPreview, ReminderRecipient, ReminderSelection, ReminderState, SmsRemindersService } from './sms-reminders.service';

@Component({
  selector: 'app-sms-reminders', host: { class: 'workspace-screen' },
  imports: [DatePipe, DecimalPipe, ReactiveFormsModule, DialogComponent, EstatePickerComponent, IconComponent, ClientQuickEditComponent],
  templateUrl: './sms-reminders.component.html',
  styles: [
    ':host{min-width:0;min-height:0}.messaging-panels{display:grid;grid-template-columns:minmax(24rem,40rem) minmax(0,1fr);gap:.75rem;min-height:0;flex:1}',
    '@media(max-width:1000px){.messaging-panels{grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:.375rem}}'
  ]
})
export class SmsRemindersComponent implements OnInit, OnDestroy {
  readonly auth = inject(AuthService);
  readonly currentYear = businessYear();
  utc(value: string): string { return /(?:Z|[+-]\d{2}:\d{2})$/.test(value) ? value : value + 'Z'; }
  private readonly api = inject(SmsRemindersService);
  private readonly billing = inject(BillingService);
  private readonly templatesApi = inject(MessageTemplatesService);
  private readonly dialogs = inject(DialogService);
  private readonly excel = inject(StatementExcelService);
  readonly form = new FormGroup({
    estateId: new FormControl<number | null>(null),
    road: new FormControl('', { nonNullable: true }),
    period: new FormControl('', { nonNullable: true }),
    status: new FormControl('Active', { nonNullable: true }),
    balance: new FormControl('all', { nonNullable: true }),
    channel: new FormControl('either', { nonNullable: true }),
    search: new FormControl('', { nonNullable: true, validators: Validators.maxLength(100) }),
    mode: new FormControl('template', { nonNullable: true }),
    customMessage: new FormControl('', { nonNullable: true, validators: Validators.maxLength(1000) }),
    templateId: new FormControl<number | null>(null),
    templateSearch: new FormControl('', { nonNullable: true, validators: Validators.maxLength(100) })
  });
  private readonly values = signal(this.form.getRawValue());
  readonly page = signal<ReminderCustomers | null>(null);
  readonly rows = signal<ReminderCustomer[]>([]);
  /** Rows matching the filters, before the network exclusion and the balance rule. */
  readonly matching = computed(() => {
    const f = this.values(); const search = f.search.trim().toLocaleLowerCase();
    return this.rows().filter(x => (!search || [x.name,x.account,x.contact,x.houseNo,x.road].some(v => v?.toLocaleLowerCase().includes(search))) &&
      (f.channel === 'all' || (f.channel === 'sms' && x.smsAllowed) || (f.channel === 'whatsapp' && x.whatsAppAllowed) ||
        (f.channel === 'either' && (x.smsAllowed || x.whatsAppAllowed)) ||
        (f.channel === 'both' && x.smsAllowed && x.whatsAppAllowed) || (f.channel === 'neither' && !x.smsAllowed && !x.whatsAppAllowed)) &&
      (f.balance === 'all' || (f.balance === 'owing' && x.balance !== null && x.balance > 0) ||
        (f.balance === 'clear' && x.balance !== null && x.balance <= 0) || (f.balance === 'missing' && x.balanceRows === 0) ||
        (f.balance === 'duplicate' && x.balanceRows > 1)));
  });
  /** The table: excluded numbers are hidden, and a message with <Bal> lists only clients who owe. */
  readonly visible = computed(() => this.matching().filter(x => !this.blocked(x) && (!this.needsBalance() || (x.balance !== null && x.balance > 0))));
  readonly needsBalance = computed(() => this.sourceText().toLowerCase().includes('<bal>'));
  /** Select all ticks only clients an SMS can reach: SMS allowed and a 10-digit Safaricom number. */
  readonly eligibleShown = computed(() => this.visible().filter(x => sendable(x)));
  readonly allShownSelected = computed(() => this.eligibleShown().length > 0 && this.eligibleShown().every(x => this.selected().has(x.customerId)));
  /** SMS goes through Safaricom; flag numbers on other networks or of the wrong length. */
  readonly smsInScope = computed(() => this.values().channel !== 'whatsapp' && this.values().channel !== 'neither');
  readonly excludeRisky = signal(false);
  readonly riskyShown = computed(() => this.smsInScope() ? this.matching().filter(x => phoneIssue(x.contact)).length : 0);
  readonly issue = phoneIssue;
  readonly estates = signal<Estate[]>([]);
  readonly templates = signal<MessageTemplate[]>([]);
  readonly templateTotal = signal(0);
  readonly templatesBusy = signal(false);
  private readonly estateError = signal('');
  private readonly templateError = signal('');
  readonly optionsError = computed(() => [this.estateError(), this.templateError()].filter(Boolean).join(' '));
  readonly selected = signal<Set<number>>(new Set());
  /** Only ticked clients still listed in the table are reviewed and sent. */
  readonly selectedRows = computed(() => this.visible().filter(x => this.selected().has(x.customerId)));
  readonly smsCount = computed(() => this.selectedRows().filter(x => x.smsAllowed).length);
  readonly waCount = computed(() => this.selectedRows().filter(x => x.whatsAppAllowed).length);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly error = signal('');
  readonly preview = signal<ReminderPreview | null>(null);
  readonly focused = signal<ReminderCustomer | null>(null);
  readonly clientPreview = signal<ReminderRecipient | null>(null);
  readonly clientPreviewError = signal('');
  readonly clientPreviewBusy = signal(false);
  readonly clientBlockedReason = signal<string | null>(null);
  /** The client whose name / tel is being fixed in the quick edit dialog. */
  readonly editId = signal<number | null>(null);
  readonly canEditClient = computed(() => this.auth.can('customers.write'));
  readonly sourceText = computed(() => {
    const v = this.values();
    return v.mode === 'custom' ? v.customMessage : this.templates().find(t => t.id === v.templateId)?.template ?? '';
  });
  readonly messageReady = computed(() => this.values().mode === 'custom'
    ? this.sourceText().trim().length > 0 && this.sourceText().length <= 1000
    : this.values().templateId !== null && !!this.sourceText());
  /** The user's last send list. The server sends it in the background; the next send replaces it. */
  readonly batch = signal<ReminderBatch | null>(null);
  readonly batchBusy = signal(false);
  readonly batchError = signal('');
  readonly view = signal<'clients' | 'last'>('clients');
  readonly eligible = computed(() => this.preview()?.items.filter(x => x.eligible).length ?? 0);
  readonly pending = computed(() => this.batch()?.items.filter(x => x.state === 'Pending').length ?? 0);
  readonly accepted = computed(() => this.batch()?.items.filter(x => x.state === 'Accepted').length ?? 0);
  readonly unconfirmed = computed(() => this.batch()?.items.filter(x => x.state === 'Unknown' || x.state === 'Dispatching').length ?? 0);
  /** Accepted messages whose delivery is still being checked (the server stops 26 hours after sending). */
  readonly awaitingDelivery = computed(() => {
    const b = this.batch(); if (!b) return 0;
    const fresh = Date.now() - new Date(this.utc(b.createdUtc)).getTime() < 26 * 3600_000;
    return fresh ? b.items.filter(x => x.state === 'Accepted' && !finalDelivery.has(x.delivery ?? '')).length : 0;
  });
  readonly attempted = computed(() => this.batch()?.items.filter(x => ['Dispatching', 'Accepted', 'Rejected', 'Unknown'].includes(x.state)).length ?? 0);
  private dead = false;
  private listTicket = 0;
  private templateTicket = 0;
  private pollTimer: ReturnType<typeof setTimeout> | null = null;
  private clientTicket = 0;
  private loadedFilter = '';
  private templateTerm = '';
  private previewSelection: ReminderSelection | null = null;
  private requestId: string | null = null;
  private changes: Subscription | null = null;
  private previewTimer: ReturnType<typeof setTimeout> | null = null;
  private filterKey(): string {
    const f = this.form.getRawValue(); return JSON.stringify([f.estateId, f.road, f.period, f.status]);
  }
  private selectionKey(): string {
    const f = this.form.getRawValue(); return JSON.stringify([this.filterKey(),f.search,f.balance,f.channel]);
  }
  filtersMatch(): boolean { return this.loadedFilter === this.filterKey(); }
  ngOnInit(): void {
    let previous = this.selectionKey(); let server = this.filterKey(); let message = this.messageKey();
    this.changes = this.form.valueChanges.subscribe(() => {
      this.values.set(this.form.getRawValue());
      const next = this.selectionKey(); const nextServer = this.filterKey(); const nextMessage = this.messageKey();
      if (previous !== next) { this.selected.set(new Set()); this.preview.set(null); this.clearFocus(); }
      if (server !== nextServer) { this.listTicket++; this.loading.set(false); }
      if (message !== nextMessage) { this.preview.set(null); this.refreshClientPreview(); }
      previous = next; server = nextServer; message = nextMessage;
    });
    void this.loadOptions(); void this.loadTemplates(); void this.load(); void this.loadLatest();
  }
  ngOnDestroy(): void {
    this.dead = true; this.listTicket++; this.templateTicket++; this.clientTicket++;
    if (this.previewTimer !== null) clearTimeout(this.previewTimer);
    if (this.pollTimer !== null) clearTimeout(this.pollTimer);
    this.changes?.unsubscribe();
  }
  private messageKey(): string {
    const v = this.form.getRawValue(); return JSON.stringify([v.mode,v.templateId,v.customMessage]);
  }
  async loadOptions(): Promise<void> {
    try { const values = await this.billing.estateOptions(); if (!this.dead) { this.estates.set(values); this.estateError.set(''); } }
    catch (e) { if (!this.dead) this.estateError.set(this.message(e)); }
  }
  async loadTemplates(more = false): Promise<void> {
    if (this.templatesBusy() || this.busy()) return;
    const term = this.form.controls.templateSearch.value.trim();
    if (term.length > 100) return;
    if (more && term !== this.templateTerm) more = false;
    const ticket = ++this.templateTicket; this.templatesBusy.set(true); this.templateError.set('');
    try {
      const page = await this.templatesApi.list(term, more ? this.templates().length : 0, 15);
      if (this.dead || ticket !== this.templateTicket) return;
      this.templates.set(more ? [...this.templates(), ...page.items] : page.items); this.templateTotal.set(page.total); this.templateTerm = term;
      if (!this.templates().some(x => x.id === this.form.controls.templateId.value)) this.form.controls.templateId.setValue(this.templates()[0]?.id ?? null);
      this.refreshClientPreview();
    } catch (e) { if (!this.dead) this.templateError.set(this.message(e)); }
    finally { if (!this.dead && ticket === this.templateTicket) this.templatesBusy.set(false); }
  }
  async load(): Promise<void> {
    if (this.busy() || this.loading()) return;
    const key = this.filterKey(); const ticket = ++this.listTicket; const f = this.form.getRawValue();
    this.loading.set(true); this.error.set(''); this.selected.set(new Set()); this.preview.set(null); this.clearFocus();
    this.rows.set([]); this.page.set(null); this.loadedFilter = '';
    try {
      const page = await this.api.customers(f.estateId, f.road, f.period, 'Active');
      if (this.dead || ticket !== this.listTicket || key !== this.filterKey()) return;
      this.rows.set(page.items); this.page.set(page); this.loadedFilter = key;
    } catch (e) { if (!this.dead && ticket === this.listTicket) this.error.set(this.message(e)); }
    finally { if (!this.dead && ticket === this.listTicket) this.loading.set(false); }
  }
  pickEstate(id: number | null): void { this.form.controls.estateId.setValue(id); void this.load(); }
  toggle(row: ReminderCustomer, checked: boolean): void {
    if (this.busy() || !this.filtersMatch()) return;
    const values = new Set(this.selected());
    if (checked && this.blocked(row)) return;
    if (checked && values.size >= 5000) { this.error.set('Select at most 5,000 recipients per confirmed batch.'); return; }
    if (checked) values.add(row.customerId); else values.delete(row.customerId);
    this.selected.set(values); this.preview.set(null); this.focusClient(row);
  }
  selectClients(kind: 'all' | 'sms' | 'whatsapp'): void {
    if (this.busy() || !this.filtersMatch()) return;
    const rows = this.visible().filter(x => !this.blocked(x) && (kind === 'all' ? sendable(x) : kind === 'sms' ? x.smsAllowed : x.whatsAppAllowed));
    if (rows.length > 5000) { this.error.set('More than 5,000 customers match. Narrow the filters; no partial selection was made.'); return; }
    this.selected.set(new Set(rows.map(x => x.customerId))); this.preview.set(null);
    if (rows[0]) this.focusClient(rows[0]);
  }
  blocked(row: ReminderCustomer): boolean { return this.excludeRisky() && this.smsInScope() && phoneIssue(row.contact) !== null; }
  toggleExcludeRisky(): void {
    if (this.busy()) return;
    const on = !this.excludeRisky(); this.excludeRisky.set(on);
    if (!on) return;
    const keep = new Set([...this.selected()].filter(id => { const r = this.rows().find(x => x.customerId === id); return !r || !phoneIssue(r.contact); }));
    if (keep.size !== this.selected().size) { this.selected.set(keep); this.preview.set(null); }
  }
  toggleAllShown(checked: boolean): void { if (checked) this.selectClients('all'); else this.clearSelection(); }
  async exportExcel(): Promise<void> {
    const rows = this.visible();
    if (this.busy() || !rows.length) return;
    const head = ['Client', 'Tel', 'Network check', 'Estate', 'House', 'Status', 'SMS allowed', 'WhatsApp allowed', 'Balance'];
    const text = (v: string | null | undefined) => excelText(v ?? '');
    const sheet = {
      name: 'Clients', freeze: { row: 2, column: 1 },
      autoFilters: { row: 1, lastRow: rows.length + 1, column: 1, lastColumn: head.length },
      columns: [28, 16, 14, 22, 10, 10, 12, 16, 14].map((width, i) => ({ index: i + 1, width: width * 7 })),
      rows: [
        { index: 1, cells: head.map((value, i) => ({ index: i + 1, value, style: { bold: true, backColor: '#E2E8F0' } })) },
        ...rows.map((r, n) => ({ index: n + 2, cells: [
          { index: 1, value: text(r.name) }, { index: 2, value: text(r.contact) }, { index: 3, value: this.smsInScope() ? phoneIssue(r.contact) ?? 'OK' : '' },
          { index: 4, value: text(r.estateName) }, { index: 5, value: text(r.houseNo) }, { index: 6, value: text(r.status) },
          { index: 7, value: r.smsAllowed ? 'Yes' : 'No' }, { index: 8, value: r.whatsAppAllowed ? 'Yes' : 'No' },
          r.balance === null ? { index: 9, value: '' } : { index: 9, value: excelMoney(r.balance), style: { numberFormat: '#,##0.00;[Red]-#,##0.00', hAlign: 'right' as const } }
        ] }))
      ]
    };
    try { this.excel.download(await this.excel.render({ worksheets: [sheet] }, 'sms-clients-' + new Date().toISOString().slice(0, 10))); }
    catch (e) { if (!this.dead) this.error.set(e instanceof Error ? e.message : this.message(e)); }
  }
  editClient(row: ReminderCustomer): void { if (!this.busy() && this.canEditClient()) this.editId.set(row.customerId); }
  /** Puts the saved name and tel on the listed row; the focused message preview is rebuilt with them. */
  clientSaved(c: Customer): void {
    const patch = (x: ReminderCustomer): ReminderCustomer => x.customerId === c.id ? { ...x, name: c.name, contact: c.contact1 } : x;
    this.rows.update(rows => rows.map(patch));
    const f = this.focused();
    if (f?.customerId === c.id) { this.focused.set(patch(f)); this.refreshClientPreview(); }
    if (this.selected().has(c.id)) this.preview.set(null);
    if (this.excludeRisky() && this.smsInScope() && phoneIssue(c.contact1)) { const s = new Set(this.selected()); s.delete(c.id); this.selected.set(s); }
  }
  clearSelection(): void { if (!this.busy()) { this.selected.set(new Set()); this.preview.set(null); this.clearFocus(); } }
  focusClient(row: ReminderCustomer): void {
    if (this.busy() || !this.filtersMatch()) return;
    this.focused.set(row); this.refreshClientPreview();
  }
  clearFocus(): void {
    this.focused.set(null); this.clientTicket++; this.clientPreview.set(null); this.clientPreviewError.set('');
    this.clientBlockedReason.set(null); this.clientPreviewBusy.set(false);
    if (this.previewTimer !== null) { clearTimeout(this.previewTimer); this.previewTimer = null; }
  }
  private selection(ids: number[]): ReminderSelection {
    const f = this.form.getRawValue();
    return { templateId: f.mode === 'custom' ? 0 : f.templateId ?? 0, rowIds: [], customerIds: ids,
      customMessage: f.mode === 'custom' ? f.customMessage : null };
  }
  private refreshClientPreview(): void {
    const ticket = ++this.clientTicket;
    if (this.previewTimer !== null) clearTimeout(this.previewTimer);
    this.clientPreview.set(null); this.clientPreviewError.set(''); this.clientBlockedReason.set(null);
    const row = this.focused();
    if (!row || !this.messageReady() || this.dead) { this.clientPreviewBusy.set(false); return; }
    this.clientPreviewBusy.set(true);
    const input = this.selection([row.customerId]);
    this.previewTimer = setTimeout(() => {
      this.previewTimer = null;
      void this.api.preview(input).then(p => {
        if (this.dead || ticket !== this.clientTicket) return;
        this.clientPreview.set(p.items[0] ?? null); this.clientBlockedReason.set(p.blockedReason);
      }).catch(e => { if (!this.dead && ticket === this.clientTicket) this.clientPreviewError.set(this.message(e)); })
        .finally(() => { if (!this.dead && ticket === this.clientTicket) this.clientPreviewBusy.set(false); });
    }, 180);
  }
  async showPreview(): Promise<void> {
    if (this.busy() || !this.filtersMatch() || !this.messageReady() || !this.selectedRows().length) return;
    this.busy.set(true); this.error.set('');
    const selection = this.selection(this.selectedRows().map(x => x.customerId).sort((a, b) => a - b));
    try {
      const value = await this.api.preview(selection); if (this.dead) return;
      this.previewSelection = selection; this.requestId = crypto.randomUUID(); this.preview.set(value);
    } catch (e) { if (!this.dead) this.error.set(this.message(e)); }
    finally { if (!this.dead) this.busy.set(false); }
  }
  closePreview(): void { if (!this.busy()) { this.preview.set(null); this.previewSelection = null; this.requestId = null; } }
  async confirmSend(): Promise<void> {
    const preview = this.preview(); const selection = this.previewSelection; const id = this.requestId;
    if (this.busy() || !this.auth.can('messages.send') || !preview || preview.blockedReason || !this.eligible() || !selection || !id) return;
    this.busy.set(true);
    try {
      if (!await this.dialogs.confirm('Queue SMS messages', `Queue the exact previewed messages to ${this.eligible()} eligible recipients for ${preview.year}, using sender ${preview.senderId || '(default)'}? The server sends them in the background, even if you leave this screen. This list replaces your last send list. Blocked recipients are skipped. The provider may charge for each attempt.`, 'Queue and send', 'Cancel') || this.dead) return;
      const batch = await this.api.create(id, preview.version, selection);
      if (this.dead) return;
      this.preview.set(null); this.previewSelection = null; this.requestId = null; this.error.set('');
      this.selected.set(new Set()); this.batch.set(batch); this.batchError.set(''); this.view.set('last'); this.schedulePoll();
    } catch (e) { if (!this.dead) this.error.set(this.message(e)); }
    finally { if (!this.dead) this.busy.set(false); }
  }
  async loadLatest(): Promise<void> {
    try { const value = await this.api.latest(); if (!this.dead) { this.batch.set(value); this.batchError.set(''); this.schedulePoll(); } }
    catch (e) { if (!this.dead) this.batchError.set(this.message(e)); }
  }
  showLast(): void { this.view.set('last'); void this.refreshBatch(); }
  /** Re-reads the list every 3 seconds while recipients are still pending, then every minute while delivery is being checked. */
  private schedulePoll(): void {
    if (this.pollTimer !== null) { clearTimeout(this.pollTimer); this.pollTimer = null; }
    if (this.dead || !this.batch() || (!this.pending() && !this.awaitingDelivery())) return;
    this.pollTimer = setTimeout(() => { this.pollTimer = null; void this.refreshBatch(); }, this.pending() ? 3000 : 60_000);
  }
  deliveryLabel(item: ReminderItem): string {
    if (item.delivery) return deliveryLabels[item.delivery] ?? item.delivery;
    return item.state === 'Accepted' ? 'Waiting' : '-';
  }
  deliveryClass(item: ReminderItem): string {
    return item.delivery === 'DeliveredToTerminal' ? 'text-green-800' : failedDelivery.has(item.delivery ?? '') ? 'text-red-800' : 'text-slate-600';
  }
  async refreshBatch(): Promise<void> {
    const b = this.batch();
    if (!b || this.batchBusy()) return;
    this.batchBusy.set(true);
    try { const value = await this.api.batch(b.id); if (!this.dead) { this.batch.set(value); this.batchError.set(''); } }
    catch (e) { if (!this.dead) this.batchError.set(this.message(e)); }
    finally { if (!this.dead) { this.batchBusy.set(false); this.schedulePoll(); } }
  }
  async stopSending(): Promise<void> {
    const b = this.batch();
    if (!b || this.busy() || !this.pending() || !this.auth.can('messages.send')) return;
    if (!await this.dialogs.confirm('Stop sending', `Stop the ${this.pending()} messages not sent yet? Messages already sent cannot be recalled.`, 'Stop', 'Keep sending') || this.dead) return;
    this.busy.set(true);
    try { const value = await this.api.stop(b.id); if (!this.dead) { this.batch.set(value); this.batchError.set(''); } }
    catch (e) { if (!this.dead) this.batchError.set(this.message(e)); }
    finally { if (!this.dead) { this.busy.set(false); this.schedulePoll(); } }
  }
  stateClass(state: ReminderState): string {
    return state === 'Accepted' ? 'bg-green-100 text-green-900' : state === 'Pending' || state === 'Dispatching' ? 'bg-sky-100 text-sky-900'
      : state === 'Rejected' || state === 'Blocked' ? 'bg-red-100 text-red-900' : state === 'Unknown' ? 'bg-amber-100 text-amber-900' : 'bg-slate-100 text-slate-700';
  }
  private message(e: unknown): string { return e instanceof ApiError ? e.detail || e.message : 'The request failed. Refresh the saved results before continuing.'; }
}

/** Provider delivery descriptions in plain words. */
const deliveryLabels: Record<string, string> = {
  DeliveredToTerminal: 'Delivered', AbsentSubscriber: 'Number not active', DeliveryImpossible: 'Cannot deliver',
  'SenderName Blacklisted': 'Blocked our sender', SentToNetwork: 'Sent to network', Scheduled: 'Scheduled', Unknown: 'Unknown (network)'
};
const failedDelivery = new Set(['AbsentSubscriber', 'DeliveryImpossible', 'SenderName Blacklisted']);
const finalDelivery = new Set(['DeliveredToTerminal', ...failedDelivery]);
const networks: [string, string, string][] = [
  ['0100', '0108', 'Airtel'], ['0730', '0739', 'Airtel'], ['0750', '0756', 'Airtel'], ['0762', '0762', 'Airtel'], ['0780', '0789', 'Airtel'],
  ['0763', '0766', 'Equitel'], ['0770', '0779', 'Telkom'], ['0120', '0129', 'Telkom']
];
/** Local 10-digit form (07…/01…) of a stored number: accepts +254…, 254…, 7…/1… with spaces or dashes. */
export function localNumber(contact: string | null | undefined): string {
  const d = (contact ?? '').replace(/[\s\-+()]/g, '');
  if (d.length === 12 && d.startsWith('254')) return '0' + d.slice(3);
  if (d.length === 9 && /^[17]/.test(d)) return '0' + d;
  return d;
}
/** An SMS can reach the client: SMS allowed and a 10-digit Safaricom number. */
export function sendable(row: ReminderCustomer): boolean { return row.smsAllowed && phoneIssue(row.contact) === null; }
/** Why an SMS to this number is likely to fail on the Safaricom gateway, or null. */
export function phoneIssue(contact: string | null | undefined): string | null {
  const n = localNumber(contact);
  if (n.length !== 10 || !/^\d+$/.test(n)) return 'Incomplete';
  const p = n.slice(0, 4);
  return networks.find(([from, to]) => p >= from && p <= to)?.[2] ?? null;
}
