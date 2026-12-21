import { inject, Injectable } from '@angular/core';
import { Api, Role, RoleInput, UserAccount, UserChanges, UserCreate } from '../../api';

/** Every permission, grouped by module, in the server's canonical order (Permissions.All). */
export const PERMISSION_GROUPS = [
  { module: 'Estates', items: [{ code: 'estates.read', label: 'View estates' }, { code: 'estates.write', label: 'Add and edit estates' }] },
  { module: 'Customers', items: [{ code: 'customers.read', label: 'View customers' }, { code: 'customers.write', label: 'Add and edit customers' }] },
  { module: 'Opening balances', items: [{ code: 'opening-balances.read', label: 'View opening balances' }, { code: 'opening-balances.write', label: 'Change opening balances' }] },
  { module: 'Company settings', items: [{ code: 'settings.read', label: 'View company settings' }, { code: 'settings.write', label: 'Change company settings' }] },
  { module: 'Messages', items: [{ code: 'messages.read', label: 'View message templates' }, { code: 'messages.write', label: 'Add and edit message templates' }, { code: 'messages.send', label: 'Send test SMS' }] },
  { module: 'M-Pesa', items: [{ code: 'mpesa.read', label: 'View M-Pesa payments' }, { code: 'mpesa.delete', label: 'Delete unmatched M-Pesa payments' }] },
  { module: 'Expenses', items: [{ code: 'expenses.read', label: 'View expenses, bills and suppliers' }, { code: 'expenses.write', label: 'Add and edit expenses, suppliers and types' }, { code: 'expenses.pay', label: 'Pay bills' }] },
  { module: 'Services', items: [{ code: 'services.read', label: 'View services' }, { code: 'services.write', label: 'Add and edit services' }] },
  { module: 'Invoices', items: [{ code: 'invoices.read', label: 'View invoices, payments and receivables' }, { code: 'invoices.write', label: 'Create and cancel invoices' }, { code: 'payments.receive', label: 'Receive and reverse payments' }] },
  { module: 'Money accounts', items: [{ code: 'accounts.read', label: 'View money accounts' }, { code: 'accounts.write', label: 'Add and edit money accounts' }] },
  { module: 'Billing', items: [{ code: 'billing.read', label: 'View billing, runs and payments' }, { code: 'billing.generate', label: 'Generate a billing year' }, { code: 'billing.payments', label: 'Receive regular-customer payments' }, { code: 'billing.reverse', label: 'Reverse regular-customer payments' }, { code: 'billing.edit', label: 'Change a month amount directly (double-click)' }] },
  { module: 'Users', items: [{ code: 'users.manage', label: 'Manage users' }] }
] as const;

export const ALL_PERMISSIONS: string[] = PERMISSION_GROUPS.flatMap(g => g.items.map(i => i.code));

export function permissionLabel(code: string): string {
  for (const g of PERMISSION_GROUPS) for (const i of g.items) if (i.code === code) return i.label;
  return code;
}

/** M07 roles and users API. The server enforces Admin-only role changes and managers' limits; the UI only mirrors them. */
@Injectable({ providedIn: 'root' })
export class AccessService {
  private readonly api = inject(Api);
  roles(): Promise<Role[]> { return this.api.request<Role[]>('/roles'); }
  role(id: number): Promise<Role> { return this.api.request<Role>(`/roles/${id}`); }
  createRole(input: RoleInput): Promise<Role> { return this.api.request<Role>('/roles', input); }
  updateRole(id: number, version: string, changes: RoleInput): Promise<Role> { return this.api.request<Role>(`/roles/${id}`, { version, changes }, 'PUT'); }
  deleteRole(id: number, version: string): Promise<void> { return this.api.request<void>(`/roles/${id}/delete`, { version }); }
  users(): Promise<UserAccount[]> { return this.api.request<UserAccount[]>('/users'); }
  user(id: number): Promise<UserAccount> { return this.api.request<UserAccount>(`/users/${id}`); }
  createUser(input: UserCreate): Promise<UserAccount> { return this.api.request<UserAccount>('/users', input); }
  updateUser(id: number, version: string, changes: UserChanges): Promise<UserAccount> { return this.api.request<UserAccount>(`/users/${id}`, { version, changes }, 'PUT'); }
  resetPassword(id: number, version: string, password: string): Promise<UserAccount> {
    return this.api.request<UserAccount>(`/users/${id}/reset-password`, { version, password });
  }
}

/** A readable temporary password (no look-alike characters), 14 characters, from the browser's secure random source. */
export function temporaryPassword(): string {
  const chars = 'ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789';
  const bytes = crypto.getRandomValues(new Uint32Array(14));
  return Array.from(bytes, b => chars[b % chars.length]).join('');
}
