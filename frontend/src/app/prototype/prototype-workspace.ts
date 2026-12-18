import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { DatePipe, DecimalPipe } from '@angular/common';
import { Api, Session } from '../api';
// Retired prototype app.Estates shape. /api/estates now serves canonical dbo.estate (M03); this unrouted screen is history only.
type Estate = { id: number; code: string; name: string; defaultCharge: number };
type Customer = { id: number; accountNumber: string; estateId: number; name: string; contact: string; billingStartDate: string };
type Opening = { amount: number; businessDate: string; currency: string; reason: string; provenance: string; actor: string; recordedUtc: string; correlationId: string };
type Detail = { customer: Customer; opening: Opening };

const today = () => new Date().toLocaleDateString('en-CA', { timeZone: 'Africa/Nairobi' });
@Component({ selector: 'app-prototype-workspace', imports: [FormsModule, DatePipe, DecimalPipe], templateUrl: './prototype-workspace.html', styleUrl: './prototype-workspace.css' })
export class PrototypeWorkspace {
  private api = inject(Api);
  session = signal<Session | null>(null); ready = signal(false); busy = signal(false); error = signal(''); notice = signal('');
  page = signal<'estates' | 'customers'>('estates'); estates = signal<Estate[]>([]); customers = signal<Customer[]>([]); detail = signal<Detail | null>(null);
  username = ''; password = '';
  estate = { code: '', name: '', defaultCharge: 0 };
  customer = this.emptyCustomer();
  constructor() { void this.restore(); }
  private emptyCustomer() { return { estateId: 0, name: '', contact: '', billingStartDate: today(), openingAmount: 0, openingDate: today(), currency: 'KES', openingReason: 'Synthetic test opening' }; }
  can(permission: string) { return this.session()?.permissions.includes(permission) ?? false; }
  private async run(action: () => Promise<void>) { this.busy.set(true); this.error.set(''); this.notice.set(''); try { await action(); } catch (e) { this.error.set(e instanceof Error ? e.message : 'Request failed.'); } finally { this.busy.set(false); } }
  private async restore() { try { this.session.set(await this.api.request<Session>('/auth/me')); await this.api.refreshCsrf(); await this.load(); } catch { this.session.set(null); } finally { this.ready.set(true); } }
  async login() { await this.run(async () => { await this.api.refreshCsrf(); this.session.set(await this.api.request<Session>('/auth/login', { username: this.username, password: this.password })); this.password = ''; await this.api.refreshCsrf(); await this.load(); }); }
  async logout() { await this.run(async () => { await this.api.request('/auth/logout', {}); this.session.set(null); this.estates.set([]); this.customers.set([]); this.detail.set(null); await this.api.refreshCsrf(); }); }
  async load() {
    if (this.can('estates.read')) this.estates.set(await this.api.request<Estate[]>('/estates'));
    if (this.can('customers.read')) this.customers.set(await this.api.request<Customer[]>('/customers'));
  }
  async saveEstate() { await this.run(async () => { await this.api.request('/estates', this.estate); this.estate = { code: '', name: '', defaultCharge: 0 }; await this.load(); this.notice.set('Estate created.'); }); }
  async saveCustomer() { await this.run(async () => { const saved = await this.api.request<Customer>('/customers', this.customer); this.customer = this.emptyCustomer(); await this.load(); if (this.can('opening-balances.read')) this.detail.set(await this.api.request<Detail>('/customers/' + saved.id)); this.notice.set('Customer and audited test opening saved.'); }); }
  async view(customer: Customer) { await this.run(async () => this.detail.set(await this.api.request<Detail>('/customers/' + customer.id))); }
}
