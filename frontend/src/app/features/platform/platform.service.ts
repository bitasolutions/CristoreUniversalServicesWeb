import { inject, Injectable } from '@angular/core';
import { Api, CreateTenantInput, PlatformTenant, ProvisionResult } from '../../api';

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
}

/** Default database name, as the server derives it: Cristore_ plus the code with - as _. */
export function defaultDatabaseName(code: string): string { return 'Cristore_' + code.trim().toLowerCase().replace(/-/g, '_'); }
