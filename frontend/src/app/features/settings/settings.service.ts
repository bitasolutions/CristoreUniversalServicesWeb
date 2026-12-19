import { inject, Injectable } from '@angular/core';
import { Api, CompanySettings, CompanySettingsInput, SmsSettings, SmsSettingsInput } from '../../api';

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
}
