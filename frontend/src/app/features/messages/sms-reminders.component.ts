import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, OnDestroy, OnInit, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { Subscription } from 'rxjs';
import { ApiError, Estate, MessageTemplate } from '../../api';
import { AuthService } from '../../core/auth.service';
import { businessYear } from '../../core/business-time';
import { DialogComponent } from '../../shared/dialog.component';
import { DialogService } from '../../shared/dialog.service';
import { EstatePickerComponent } from '../../shared/estate-picker.component';
import { IconComponent } from '../../shared/icon.component';
import { RecordsPagerComponent } from '../../shared/records-pager.component';
import { BillingService } from '../billing/billing.service';
import { MessageTemplatesService } from './message-templates.service';
import { ReminderBatch, ReminderCustomer, ReminderCustomers, ReminderPreview, ReminderRecipient, ReminderSelection, ReminderSummary, SmsRemindersService } from './sms-reminders.service';

@Component({
  selector: 'app-sms-reminders', host: { class: 'workspace-screen' },
  imports: [DatePipe, DecimalPipe, ReactiveFormsModule, DialogComponent, EstatePickerComponent, IconComponent, RecordsPagerComponent],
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
  readonly visible = computed(() => {
    const f = this.values(); const search = f.search.trim().toLocaleLowerCase();
    return this.rows().filter(x => (!search || [x.name,x.account,x.contact,x.houseNo,x.road].some(v => v?.toLocaleLowerCase().includes(search))) &&
      (f.channel === 'all' || (f.channel === 'sms' && x.smsAllowed) || (f.channel === 'whatsapp' && x.whatsAppAllowed) ||
        (f.channel === 'either' && (x.smsAllowed || x.whatsAppAllowed)) ||
        (f.channel === 'both' && x.smsAllowed && x.whatsAppAllowed) || (f.channel === 'neither' && !x.smsAllowed && !x.whatsAppAllowed)) &&
      (f.balance === 'all' || (f.balance === 'owing' && x.balance !== null && x.balance > 0) ||
        (f.balance === 'clear' && x.balance !== null && x.balance <= 0) || (f.balance === 'missing' && x.balanceRows === 0) ||
        (f.balance === 'duplicate' && x.balanceRows > 1)));
  });
  /** SMS goes through Safaricom; flag numbers on other networks or of the wrong length. */
  readonly smsInScope = computed(() => this.values().channel !== 'whatsapp' && this.values().channel !== 'neither');
  readonly excludeRisky = signal(false);
  readonly riskyShown = computed(() => this.smsInScope() ? this.visible().filter(x => phoneIssue(x.contact)).length : 0);
  readonly issue = phoneIssue;
  readonly estates = signal<Estate[]>([]);
  readonly templates = signal<MessageTemplate[]>([]);
  readonly templateTotal = signal(0);
  readonly templatesBusy = signal(false);
  private readonly estateError = signal('');
  private readonly templateError = signal('');
  readonly optionsError = computed(() => [this.estateError(), this.templateError()].filter(Boolean).join(' '));
  readonly selected = signal<Set<number>>(new Set());
  readonly selectedRows = computed(() => this.rows().filter(x => this.selected().has(x.customerId)));
  readonly smsCount = computed(() => this.selectedRows().filter(x => x.smsAllowed).length);
  readonly waCount = computed(() => this.selectedRows().filter(x => x.whatsAppAllowed).length);
  readonly loading = signal(false);
  readonly busy = signal(false);
  readonly sending = signal(false);
  readonly stopping = signal(false);
  readonly error = signal('');
  readonly preview = signal<ReminderPreview | null>(null);
  readonly focused = signal<ReminderCustomer | null>(null);
  readonly clientPreview = signal<ReminderRecipient | null>(null);
  readonly clientPreviewError = signal('');
  readonly clientPreviewBusy = signal(false);
  readonly clientBlockedReason = signal<string | null>(null);
  readonly sourceText = computed(() => {
    const v = this.values();
    return v.mode === 'custom' ? v.customMessage : this.templates().find(t => t.id === v.templateId)?.template ?? '';
  });
  readonly messageReady = computed(() => this.values().mode === 'custom'
    ? this.sourceText().trim().length > 0 && this.sourceText().length <= 1000
    : this.values().templateId !== null && !!this.sourceText());
  readonly batch = signal<ReminderBatch | null>(null);
  readonly historyOpen = signal(false);
  readonly history = signal<ReminderSummary[]>([]);
  readonly historyTotal = signal<number | null>(null);
  readonly historyBusy = signal(false);
  readonly historyError = signal('');
  readonly eligible = computed(() => this.preview()?.items.filter(x => x.eligible).length ?? 0);
  readonly pending = computed(() => this.batch()?.items.filter(x => x.state === 'Pending').length ?? 0);
  readonly accepted = computed(() => this.batch()?.items.filter(x => x.state === 'Accepted').length ?? 0);
  readonly unconfirmed = computed(() => this.batch()?.items.filter(x => x.state === 'Unknown' || x.state === 'Dispatching').length ?? 0);
  readonly attempted = computed(() => this.batch()?.items.filter(x => ['Dispatching', 'Accepted', 'Rejected', 'Unknown'].includes(x.state)).length ?? 0);
  private dead = false;
  private listTicket = 0;
  private templateTicket = 0;
  private historyTicket = 0;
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
    void this.loadOptions(); void this.loadTemplates(); void this.load();
  }
  ngOnDestroy(): void {
    this.dead = true; this.stopping.set(true); this.listTicket++; this.templateTicket++; this.historyTicket++; this.clientTicket++;
    if (this.previewTimer !== null) clearTimeout(this.previewTimer);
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
    const rows = this.visible().filter(x => !this.blocked(x) && (kind === 'all' || (kind === 'sms' ? x.smsAllowed : x.whatsAppAllowed)));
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
    if (this.busy() || !this.filtersMatch() || !this.messageReady() || !this.selected().size) return;
    this.busy.set(true); this.error.set('');
    const selection = this.selection([...this.selected()].sort((a, b) => a - b));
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
      if (!await this.dialogs.confirm('Send SMS messages', `Send the exact previewed messages to ${this.eligible()} eligible recipients for ${preview.year}, using sender ${preview.senderId || '(default)'}? Blocked recipients will be skipped. The provider may charge for each attempt.`, 'Send', 'Cancel') || this.dead) return;
      const batch = await this.api.create(id, preview.version, selection);
      if (this.dead) return;
      this.preview.set(null); this.batch.set(batch); this.error.set('');
      await this.sendLoop();
    } catch (e) { if (!this.dead) this.error.set(this.message(e)); }
    finally { if (!this.dead) this.busy.set(false); }
  }
  private async sendLoop(): Promise<void> {
    this.sending.set(true); this.stopping.set(false);
    try {
      while (!this.dead && !this.stopping() && this.pending() > 0) {
        const before = this.batch()!; const next = await this.api.next(before.id);
        if (this.dead) return;
        const updates = new Map(next.items.map(item => [item.id, item]));
        const merged = { ...next, items: before.items.map(item => updates.get(item.id) ?? item) };
        this.batch.set(merged);
        if (merged.items.filter(x => x.state === 'Pending').length >= before.items.filter(x => x.state === 'Pending').length) {
          this.error.set('No pending recipient changed. Sending stopped; refresh the saved result before continuing.'); break;
        }
      }
    } finally { if (!this.dead) this.sending.set(false); }
  }
  async resume(): Promise<void> {
    if (this.busy() || !this.batch() || !this.pending() || !this.auth.can('messages.send')) return;
    this.busy.set(true);
    try {
      if (!await this.dialogs.confirm('Continue pending reminders', `Recheck and attempt the ${this.pending()} pending messages? Already attempted or unconfirmed messages cannot be retried. Expired or changed recipients will be blocked.`, 'Continue', 'Cancel') || this.dead) return;
      this.error.set(''); await this.sendLoop();
    } catch (e) { if (!this.dead) this.error.set(this.message(e)); }
    finally { if (!this.dead) this.busy.set(false); }
  }
  stop(): void { this.stopping.set(true); }
  async refreshBatch(): Promise<void> {
    if (this.busy() || !this.batch()) return;
    this.busy.set(true);
    try { const value = await this.api.batch(this.batch()!.id); if (!this.dead) { this.batch.set(value); this.error.set(''); } }
    catch (e) { if (!this.dead) this.error.set(this.message(e)); }
    finally { if (!this.dead) this.busy.set(false); }
  }
  closeBatch(): void { if (!this.busy()) { this.batch.set(null); this.error.set(''); } }
  async openHistory(more = false): Promise<void> {
    if (this.busy() || this.historyBusy()) return;
    this.historyOpen.set(true); this.historyBusy.set(true); this.historyError.set('');
    if (!more) { this.history.set([]); this.historyTotal.set(null); }
    const ticket = ++this.historyTicket;
    try { const value = await this.api.history(more ? this.history().length : 0); if (!this.dead && ticket === this.historyTicket) { this.history.set(more ? [...this.history(), ...value.items] : value.items); this.historyTotal.set(value.total); } }
    catch (e) { if (!this.dead && ticket === this.historyTicket) this.historyError.set(this.message(e)); }
    finally { if (!this.dead && ticket === this.historyTicket) this.historyBusy.set(false); }
  }
  closeHistory(): void { if (!this.busy() && !this.historyBusy()) this.historyOpen.set(false); }
  async viewBatch(id: string): Promise<void> {
    if (this.busy() || this.historyBusy()) return;
    this.busy.set(true);
    try { const value = await this.api.batch(id); if (!this.dead) { this.batch.set(value); this.historyOpen.set(false); this.error.set(''); } }
    catch (e) { if (!this.dead) this.historyError.set(this.message(e)); }
    finally { if (!this.dead) this.busy.set(false); }
  }
  private message(e: unknown): string { return e instanceof ApiError ? e.detail || e.message : 'The request failed. Refresh the saved results before continuing.'; }
}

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
/** Why an SMS to this number is likely to fail on the Safaricom gateway, or null. */
export function phoneIssue(contact: string | null | undefined): string | null {
  const n = localNumber(contact);
  if (n.length !== 10 || !/^\d+$/.test(n)) return 'Incomplete';
  const p = n.slice(0, 4);
  return networks.find(([from, to]) => p >= from && p <= to)?.[2] ?? null;
}
