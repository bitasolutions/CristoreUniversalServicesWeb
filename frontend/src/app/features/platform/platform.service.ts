import { inject, Injectable } from '@angular/core';
import { Api, CreateTenantInput, LicenceHistory, LicenceInput, PlatformTenant, ProvisionResult } from '../../api';

/** The four setup steps, in the order the server runs them (SqlTenantProvisioner). */
export const PROVISION_STEPS = ['Creating database…', 'Building tables…', 'Applying updates…', 'Finishing…'] as const;
export const PROVISIONING_OFF = 'Creating companies is not available on this server.';

/** Platform › Companies API (peter only; the server enforces it). */
@Injectable({ providedIn: 'root' })
export class PlatformService {
  private readonly api = inject(Api);
  list(): Promise<PlatformTenant[]> { return this.api.request<PlatformTenant[]>('/platform/tenants'); }
  create(input: CreateTenantInput): Promise<ProvisionResult> { return this.api.request<ProvisionResult>('/platform/tenants', input); }
  retry(id: string): Promise<ProvisionResult> { return this.api.request<ProvisionResult>(`/platform/tenants/${id}/retry`, {}); }
  /** Owner 29 Dec 2026: sets the company's licence (renew or reactivate) and records it in the history. */
  renew(id: string, input: LicenceInput): Promise<PlatformTenant> { return this.api.request<PlatformTenant>(`/platform/tenants/${id}/licence`, input); }
  history(id: string): Promise<LicenceHistory[]> { return this.api.request<LicenceHistory[]>(`/platform/tenants/${id}/licence-history`); }
}

/** Default database name, as the server derives it: Cristore_ plus the code with - as _. */
export function defaultDatabaseName(code: string): string { return 'Cristore_' + code.trim().toLowerCase().replace(/-/g, '_'); }
