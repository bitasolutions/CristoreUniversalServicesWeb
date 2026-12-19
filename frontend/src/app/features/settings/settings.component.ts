import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { API_BASE_URL, ApiError, CompanySettings, SmsSettings } from '../../api';
import { AuthService } from '../../core/auth.service';
import { IconComponent } from '../../shared/icon.component';
import { CompanyDialogComponent, CompanySection } from './company-dialog.component';
import { SmsDialogComponent } from './sms-dialog.component';
import { SettingsService } from './settings.service';

/** M06 tenant settings: company header + logo, WhatsApp & payments, SMS. Read-only cards; each edit opens a modal. */
@Component({
  selector: 'app-settings', imports: [IconComponent, CompanyDialogComponent, SmsDialogComponent], host: { class: 'workspace-screen' },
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
                <dt class="text-slate-500">Receipts / auto clear</dt><dd>{{ c.sendPaymentReceipt ? 'Send receipts' : 'No receipts' }} · {{ c.autoClear ? 'Auto clear on' : 'Auto clear off' }}</dd>
                <dt class="text-slate-500">M-Pesa API</dt><dd class="truncate" [title]="c.serverUrl">{{ c.mpesaApi ? 'On' : 'Off' }}@if (c.serverUrl) { · {{ c.serverUrl }}}</dd>
                <dt class="text-slate-500">Start month</dt><dd>{{ c.currentMonthAsStartMonth ? 'Current month' : 'Next month' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">Create the company details first.</p> }
          </section>
          <section class="rounded-md border border-slate-300 bg-white p-4 lg:col-span-2" aria-labelledby="sms-title">
            <div class="mb-3 flex items-center gap-2">
              <h2 id="sms-title" class="text-base font-semibold">SMS</h2>
              @if (canWrite()) { <button type="button" class="secondary ml-auto" (click)="smsOpen.set(true)">{{ sms() ? 'Edit' : 'Create' }}</button> }
            </div>
            @if (sms(); as s) {
              <dl class="grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 text-sm sm:grid-cols-[auto_1fr_auto_1fr]">
                <dt class="text-slate-500">API address</dt><dd class="truncate" [title]="s.apiAddress">{{ s.apiAddress || '-' }}</dd>
                <dt class="text-slate-500">API key</dt><dd>{{ s.apiKeySet ? 'Saved' : 'Not set' }}</dd>
                <dt class="text-slate-500">Sender / partner</dt><dd>{{ s.senderId || '-' }} · {{ s.partnerId || '-' }}</dd>
                <dt class="text-slate-500">Modem</dt><dd>{{ s.comNo || '-' }} · {{ s.baud ?? '-' }} baud · timeout {{ s.gsmTimeOut ?? '-' }}</dd>
                <dt class="text-slate-500">Mode</dt><dd>{{ s.mode ?? '-' }}</dd>
                <dt class="text-slate-500">WhatsApp test no.</dt><dd>{{ s.whatsApp || '-' }}</dd>
              </dl>
            } @else { <p class="text-sm text-slate-500">No SMS settings yet.</p> }
          </section>
        </div>
      }
    </div>
    <app-company-dialog [open]="companyOpen()" [section]="section()" [company]="company()" [logoUrl]="logoUrl()" (saved)="onCompany($event)" (closed)="companyOpen.set(false)" />
    <app-sms-dialog [open]="smsOpen()" [sms]="sms()" (saved)="sms.set($event)" (closed)="smsOpen.set(false)" />
  `
})
export class SettingsComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly base = inject(API_BASE_URL);
  private readonly settings = inject(SettingsService);
  readonly canWrite = computed(() => this.auth.can('settings.write'));
  readonly company = signal<CompanySettings | null>(null);
  readonly sms = signal<SmsSettings | null>(null);
  readonly loading = signal(false);
  readonly loaded = signal(false);
  readonly error = signal('');
  readonly companyOpen = signal(false);
  readonly smsOpen = signal(false);
  readonly section = signal<CompanySection>('header');
  /** The version busts the browser cache after a logo change. */
  readonly logoUrl = computed(() => `${this.base}/settings/company/logo?v=${encodeURIComponent(this.company()?.version ?? '')}`);

  ngOnInit(): void { void this.load(); }

  async load(): Promise<void> {
    this.loading.set(true); this.error.set('');
    try {
      const [company, sms] = await Promise.all([this.settings.company(), this.settings.sms()]);
      this.company.set(company); this.sms.set(sms); this.loaded.set(true);
    } catch (error) {
      this.error.set(error instanceof ApiError ? error.message : 'Settings could not be loaded.');
    } finally { this.loading.set(false); }
  }

  editCompany(section: CompanySection): void { this.section.set(section); this.companyOpen.set(true); }
  onCompany(company: CompanySettings): void { this.company.set(company); }
}