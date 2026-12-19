import { inject, Injectable } from '@angular/core';
import { Api, CompanySettings, CompanySettingsInput, MpesaApiSettings, MpesaApiSettingsInput, SmsSettings, SmsSettingsInput, SmsTestResult } from '../../api';

/** M06 tenant settings API. The server validates, stale-checks (version), audits, and never returns stored secrets. */
@Injectable({ providedIn: 'root' })
export class SettingsService {
  private readonly api = inject(Api);
  /** null when the tenant has no company row yet (204). */
  async company(): Promise<CompanySettings | null> { return (await this.api.request<CompanySettings | null>('/settings/company')) ?? null; }
  saveCompany(version: string | null, changes: CompanySettingsInput): Promise<CompanySettings> {
    return this.api.request<CompanySettings>('/settings/company', { version, changes }, 'PUT');
  }
  async sms(): Promise<SmsSettings | null> { return (await this.api.request<SmsSettings | null>('/settings/sms')) ?? null; }
  saveSms(version: string | null, changes: SmsSettingsInput): Promise<SmsSettings> {
    return this.api.request<SmsSettings>('/settings/sms', { version, changes }, 'PUT');
  }
  /** Live send of the desktop test message through the tenant's SMS API (messages.send; 5 a minute). */
  sendTestSms(tel: string): Promise<SmsTestResult> { return this.api.request<SmsTestResult>('/settings/sms/test', { tel }); }
  /** M10. null when no row exists yet (204). */
  async mpesaApi(): Promise<MpesaApiSettings | null> { return (await this.api.request<MpesaApiSettings | null>('/settings/mpesa-api')) ?? null; }
  saveMpesaApi(version: string | null, changes: MpesaApiSettingsInput): Promise<MpesaApiSettings> {
    return this.api.request<MpesaApiSettings>('/settings/mpesa-api', { version, changes }, 'PUT');
  }
}
