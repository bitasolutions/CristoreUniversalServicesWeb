import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { API_BASE_URL, ApiError, AutomationSettings, CompanySettings, MonthlyReminderSettings, MpesaApiSettings, PaymentLinkSettings, SmsSettings } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { CompanyDialogComponent, CompanySection } from './company-dialog.component';
import { SmsDialogComponent } from './sms-dialog.component';
import { MpesaApiDialogComponent } from './mpesa-api-dialog.component';
import { SmsTestDialogComponent } from './sms-test-dialog.component';
import { SettingsService } from './settings.service';
import { AutomationDialogComponent } from './automation-dialog.component';
import { PaymentLinksDialogComponent } from './payment-links-dialog.component';
import { MonthlyRemindersDialogComponent } from './monthly-reminders-dialog.component';
import { AutomationService } from '../automation/automation.service';

/** M06/M10 tenant settings: company header + logo, WhatsApp & payments, SMS, M-Pesa API. Read-only cards; each edit opens a modal. */
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

@Component({
  selector: 'app-settings', imports: [IconComponent, CompanyDialogComponent, SmsDialogComponent, MpesaApiDialogComponent, SmsTestDialogComponent, AutomationDialogComponent, PaymentLinksDialogComponent, MonthlyRemindersDialogComponent], host: { class: 'workspace-screen' },
  template: `
    <header class="flex shrink-0 flex-wrap items-center gap-x-4 gap-y-2 px-4 pt-4 pb-3">
      <h1 class="flex min-w-0 items-center gap-2 text-lg font-semibold"><app-icon name="settings" class="h-6 w-6 text-blue-700" />Company settings</h1>
      <button type="button" class="secondary ml-auto" [disabled]="loading()" (click)="load()">Refresh</button>
    </header>
    <div class="min-h-0 flex-1 overflow-auto overscroll-contain px-4 pb-4" tabindex="0" aria-label="Company settings">
      @if (error()) {
        <div class="flex flex-col items-center gap-3 p-8 text-center" role="alert">
          <p class="text-sm text-red-800">{{ error() }}</p><button type="button" class="secondary" (click)="load()">Try again</button>
        </div>
      } @else if (loading() && !loaded()) {
        <p class="p-8 text-center text-sm text-slate-500" role="status">Loading settings…</p>
      } @else {
        <div class="grid gap-4 lg:grid-cols-2">
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="company-header-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="company-header-title" class="text-base font-semibold">Company header</h2>
              @if (canWrite()) { <button type="button" class="secondary ml-auto" (click)="editCompany('header')">{{ company() ? 'Edit' : 'Create' }}</button> }
            </div>
            @if (company(); as c) {
              <div class="flex gap-4">
                <div class="flex h-20 w-32 shrink-0 items-center justify-center overflow-hidden rounded border border-slate-200 bg-slate-50">
                  @if (c.hasLogo) { <img [src]="logoUrl()" alt="Company logo" class="max-h-full max-w-full object-contain" /> } @else { <span class="text-xs text-slate-500">No logo</span> }
                </div>
                <dl class="grid min-w-0 flex-1 grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                  <dt class="text-slate-500">Name</dt><dd class="truncate font-semibold" [title]="c.name">{{ c.name }}</dd>
                  <dt class="text-slate-500">Address</dt><dd class="truncate" [title]="c.address">{{ c.address }}</dd>
                  <dt class="text-slate-500">Contact</dt><dd>{{ c.contact }}</dd>
                  <dt class="text-slate-500">Email</dt><dd class="truncate">{{ c.email || '-' }}</dd>
                  <dt class="text-slate-500">Till / paybill</dt><dd>{{ c.lnm || '-' }}</dd>
                  <dt class="text-slate-500">Footers</dt><dd class="whitespace-pre-line text-slate-700">{{ c.footer1 || '-' }}@if (c.footer2) {<br />{{ c.footer2 }}}</dd>
                </dl>
              </div>
            } @else { <p class="text-sm text-slate-500">No company details yet.@if (canWrite()) { Use <strong>Create</strong> to add them.}</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="messaging-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="messaging-title" class="text-base font-semibold">WhatsApp & payments</h2>
              @if (canWrite() && company()) { <button type="button" class="secondary ml-auto" (click)="editCompany('messaging')">Edit</button> }
            </div>
            @if (company(); as c) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                <dt class="text-slate-500">SMS gateway</dt><dd>{{ c.useSmsGatewayApp ? 'On' : 'Off' }}</dd>
                <dt class="text-slate-500">WhatsApp</dt><dd>{{ c.enableWhatsApp ? 'Enabled' : 'Disabled' }} · API {{ c.useWhatApi ? 'on' : 'off' }}</dd>
                <dt class="text-slate-500">WhatsApp API</dt><dd class="truncate" [title]="c.whatApiBaseUrl">{{ c.whatApiBaseUrl || '-' }}</dd>
                <dt class="text-slate-500">Instance / number</dt><dd>{{ c.instanceName || '-' }} · {{ c.senderNo || '-' }}</dd>
                <dt class="text-slate-500">WhatsApp key</dt><dd>{{ c.whatApiKeySet ? 'Saved' : 'Not set' }}</dd>
                <dt class="text-slate-500">Receipts</dt><dd>Automatic matches {{ c.sendPaymentReceipt ? 'on' : 'off' }} · By hand {{ c.manualMatchReceipt ? 'on' : 'off' }}</dd>
                <dt class="text-slate-500">Auto clear</dt><dd>{{ c.autoClear ? 'On' : 'Off' }}</dd>
                <dt class="text-slate-500">M-Pesa API</dt><dd class="truncate" [title]="c.serverUrl">{{ c.mpesaApi ? 'On' : 'Off' }}@if (c.serverUrl) { · {{ c.serverUrl }}}</dd>
                <dt class="text-slate-500">Start month</dt><dd>{{ c.currentMonthAsStartMonth ? 'Current month' : 'Next month' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">Create the company details first.</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="sms-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="sms-title" class="text-base font-semibold">SMS</h2>
              @if (canWrite()) { <button type="button" class="secondary ml-auto" (click)="smsOpen.set(true)">{{ sms() ? 'Edit' : 'Create' }}</button> }
            </div>
            @if (sms(); as s) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                <dt class="text-slate-500">API address</dt><dd class="truncate" [title]="s.apiAddress">{{ s.apiAddress || '-' }}</dd>
                <dt class="text-slate-500">API key</dt><dd>{{ s.apiKeySet ? 'Saved' : 'Not set' }}</dd>
                <dt class="text-slate-500">Sender / partner</dt><dd>{{ s.senderId || '-' }} · {{ s.partnerId || '-' }}</dd>
                <dt class="text-slate-500">Mode</dt><dd>{{ s.mode ?? '-' }}</dd>
                <dt class="text-slate-500">WhatsApp test no.</dt><dd>{{ s.whatsApp || '-' }}</dd>
              </dl>
              @if (canSend()) {
                <div class="mt-3 flex flex-wrap gap-2 border-t border-slate-100 pt-3">
                  <button type="button" class="secondary" [disabled]="!s.apiKeySet || !s.apiAddress" [attr.title]="!s.apiKeySet || !s.apiAddress ? 'Save the SMS API address and key first' : null" (click)="smsTestOpen.set(true)">Test SMS</button>
                  @if (s.whatsApp) {
                    <a class="secondary inline-flex items-center" [href]="whatsAppTestUrl(s.whatsApp)" target="_blank" rel="noopener noreferrer"
                      title="Opens WhatsApp Web with the test message to the WhatsApp test number; press send there">Test WhatsApp</a>
                  } @else { <button type="button" class="secondary" disabled title="Save a WhatsApp test number first">Test WhatsApp</button> }
                </div>
              }
            } @else { <p class="text-sm text-slate-500">No SMS settings yet.</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="mpesa-api-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="mpesa-api-title" class="text-base font-semibold">M-Pesa API</h2>
              @if (canWrite()) { <button type="button" class="secondary ml-auto" (click)="mpesaApiOpen.set(true)">{{ mpesaApi() ? 'Edit' : 'Create' }}</button> }
            </div>
            @if (mpesaApi(); as m) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                <dt class="text-slate-500">Till no</dt><dd>{{ m.shortcode || '-' }}</dd>
                <dt class="text-slate-500">Head-office code</dt><dd>{{ m.hoCode || '-' }}</dd>
                <dt class="text-slate-500">Portal initiator</dt><dd>{{ m.initiator || '-' }}</dd>
                <dt class="text-slate-500">Base URL</dt><dd class="truncate" [title]="m.baseUrl">{{ m.baseUrl || '-' }}</dd>
                <dt class="text-slate-500">Key / secret</dt><dd>{{ m.keySet ? 'Saved' : 'Not set' }} · {{ m.secretSet ? 'Saved' : 'Not set' }}</dd>
                <dt class="text-slate-500">Initiator password</dt><dd>{{ m.securitySet ? 'Saved' : 'Not set' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">No M-Pesa API settings yet.</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="automation-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="automation-title" class="text-base font-semibold">Customer numbers</h2>
              <button type="button" class="secondary ml-auto" (click)="automationOpen.set(true)">{{ canWrite() ? 'Edit' : 'View' }}</button>
            </div>
            @if (automation(); as a) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                <dt class="text-slate-500">Company letter</dt><dd>{{ a.accountPrefix || 'Not set' }}@if (a.prefixLocked) { · locked}</dd>
                <dt class="text-slate-500">Next number</dt><dd>{{ a.accountPrefix ? a.accountPrefix + a.nextNumber : '-' }}</dd>
                <dt class="text-slate-500">Without a number</dt><dd>{{ a.customersWithoutNumber }}</dd>
                <dt class="text-slate-500">ID number</dt><dd>{{ a.requireIdNo ? 'Required' : 'Optional' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">{{ automationError() || 'Not loaded.' }}</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="payment-links-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="payment-links-title" class="text-base font-semibold">Payment links</h2>
              <button type="button" class="secondary ml-auto" (click)="paymentLinksOpen.set(true)">{{ canWrite() ? 'Edit' : 'View' }}</button>
            </div>
            @if (paymentLinks(); as p) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                <dt class="text-slate-500">Customers pay by</dt><dd>{{ p.isPaybill ? 'Paybill' : 'Buy Goods' }}@if (!p.isPaybill && p.tillNumber) { · till {{ p.tillNumber }}}</dd>
                <dt class="text-slate-500">Links</dt><dd>{{ p.linkSet ? 'Generated' : 'Not generated' }}</dd>
                <dt class="text-slate-500">Pull</dt><dd>{{ p.pullEnabled ? 'Every 5 minutes' : 'Off' }}</dd>
                <dt class="text-slate-500">Auto matching</dt><dd>{{ p.autoMatch ? 'On' : 'Off' }}</dd>
                <dt class="text-slate-500">Equity Bank</dt><dd>{{ p.equityUsername ? 'Login set' : 'Not set' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">{{ paymentLinksError() || 'Not loaded.' }}</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4" aria-labelledby="monthly-reminders-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="monthly-reminders-title" class="text-base font-semibold">Monthly reminders</h2>
              <button type="button" class="secondary ml-auto" (click)="monthlyOpen.set(true)">{{ canWrite() ? 'Edit' : 'View' }}</button>
            </div>
            @if (monthly(); as m) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm">
                <dt class="text-slate-500">Status</dt><dd>@if (m.enabled) {On — day {{ m.day }} at {{ m.time }}, template {{ m.templateTitle || '(missing)' }}} @else {Off}</dd>
                <dt class="text-slate-500">Last run</dt><dd>{{ lastRun(m) }}</dd>
                <dt class="text-slate-500">Next run</dt><dd>{{ m.nextRunEat ? when(m.nextRunEat) : '-' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">{{ monthlyError() || 'Not loaded.' }}</p> }
          </section>
        </div>
      }
    </div>
    <app-company-dialog [open]="companyOpen()" [section]="section()" [company]="company()" [logoUrl]="logoUrl()" (saved)="onCompany($event)" (closed)="companyOpen.set(false)" />
    <app-sms-dialog [open]="smsOpen()" [sms]="sms()" (saved)="sms.set($event)" (closed)="smsOpen.set(false)" />
    <app-mpesa-api-dialog [open]="mpesaApiOpen()" [mpesaApi]="mpesaApi()" (saved)="mpesaApi.set($event)" (closed)="mpesaApiOpen.set(false)" />
    <app-sms-test-dialog [open]="smsTestOpen()" (closed)="smsTestOpen.set(false)" />
    <app-automation-dialog [open]="automationOpen()" [canWrite]="canWrite()" (changed)="automation.set($event)" (closed)="automationOpen.set(false)" />
    <app-payment-links-dialog [open]="paymentLinksOpen()" [canWrite]="canWrite()" [canGenerate]="auth.isAdmin()" (changed)="paymentLinks.set($event)" (closed)="paymentLinksOpen.set(false)" />
    <app-monthly-reminders-dialog [open]="monthlyOpen()" [canWrite]="canWrite()" (changed)="monthly.set($event)" (closed)="monthlyOpen.set(false)" />
  `
})
export class SettingsComponent implements OnInit {
  protected readonly auth = inject(AuthService);
  private readonly base = inject(API_BASE_URL);
  private readonly settings = inject(SettingsService);
  readonly canWrite = computed(() => this.auth.can('settings.write'));
  readonly company = signal<CompanySettings | null>(null);
  readonly mpesaApi = signal<MpesaApiSettings | null>(null);
  readonly sms = signal<SmsSettings | null>(null);
  readonly loading = signal(false);
  readonly loaded = signal(false);
  readonly error = signal('');
  readonly companyOpen = signal(false);
  readonly smsOpen = signal(false);
  readonly mpesaApiOpen = signal(false);
  readonly smsTestOpen = signal(false);
  readonly automationOpen = signal(false);
  readonly automation = signal<AutomationSettings | null>(null);
  readonly automationError = signal('');
  readonly paymentLinksOpen = signal(false);
  readonly paymentLinks = signal<PaymentLinkSettings | null>(null);
  readonly paymentLinksError = signal('');
  readonly monthlyOpen = signal(false);
  readonly monthly = signal<MonthlyReminderSettings | null>(null);
  readonly monthlyError = signal('');
  private readonly automationApi = inject(AutomationService);
  readonly canSend = computed(() => this.auth.can('messages.send'));
  readonly section = signal<CompanySection>('header');
  /** The version busts the browser cache after a logo change. */
  readonly logoUrl = computed(() => `${this.base}/settings/company/logo?v=${encodeURIComponent(this.company()?.version ?? '')}`);

  ngOnInit(): void { void this.load(); }

  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try {
      const [company, sms, mpesaApi] = await Promise.all([this.settings.company(), this.settings.sms(), this.settings.mpesaApi()]);
      this.company.set(company); this.sms.set(sms); this.mpesaApi.set(mpesaApi); this.loaded.set(true);
      // M21: its own request, so a database not yet upgraded still shows the other settings.
      this.automationError.set('');
      try { this.automation.set(await this.automationApi.settings()); }
      catch (e) { this.automation.set(null); this.automationError.set(e instanceof ApiError ? e.message : 'Customer number settings could not be loaded.'); }
      this.paymentLinksError.set('');
      try { this.paymentLinks.set(await this.automationApi.paymentLinks()); }
      catch (e) { this.paymentLinks.set(null); this.paymentLinksError.set(e instanceof ApiError ? e.message : 'Payment link settings could not be loaded.'); }
      this.monthlyError.set('');
      try { this.monthly.set(await this.automationApi.monthlyReminders()); }
      catch (e) { this.monthly.set(null); this.monthlyError.set(e instanceof ApiError ? e.message : 'Monthly reminder settings could not be loaded.'); }
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Settings could not be loaded.');
    } finally { this.loading.set(false); }
  }

  /** Desktop test WhatsApp: opens WhatsApp Web with the test message (the desktop also pressed send for the user). */
  whatsAppTestUrl(number: string): string { return `https://web.whatsapp.com/send?phone=${encodeURIComponent(number)}&text=${encodeURIComponent('This is Test Message')}`; }
  /** "March 2041 — 120 sent, 15 skipped, 1 failed"; EAT wall-clock values, so no time zone conversion. */
  lastRun(m: MonthlyReminderSettings): string {
    const r = m.lastRun;
    if (!r) return 'None yet';
    const month = `${MONTHS[r.month - 1]} ${r.year}`;
    if (r.status === 'blocked') return `${month} — blocked: ${r.message ?? ''}`;
    if (r.status === 'sending') return `${month} — sending (${r.queued} queued, ${r.skipped} skipped)`;
    return `${month} — ${r.sent ?? 0} sent, ${r.skipped} skipped, ${r.failed ?? 0} failed`;
  }
  when(eat: string): string {
    const [date, time] = eat.split('T');
    const [y, mo, d] = date.split('-').map(Number);
    return `${d} ${MONTHS[mo - 1]} ${y} ${time.slice(0, 5)}`;
  }
  editCompany(section: CompanySection): void { this.section.set(section); this.companyOpen.set(true); }
  onCompany(company: CompanySettings): void { this.company.set(company); }
}
