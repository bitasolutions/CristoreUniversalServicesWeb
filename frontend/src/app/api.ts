import { Injectable } from '@angular/core';
export interface Session { id: number; username: string; permissions: string[] }
export interface Estate { id: number; code: string; name: string; defaultCharge: number }
export interface Customer { id: number; accountNumber: string; estateId: number; name: string; contact: string; billingStartDate: string }
export interface Opening { amount: number; businessDate: string; currency: string; reason: string; provenance: string; actor: string; recordedUtc: string; correlationId: string }
export interface Detail { customer: Customer; opening: Opening }
@Injectable({ providedIn: 'root' })
export class Api {
  private csrf = '';
  async refreshCsrf() { const r = await fetch('/api/auth/csrf', { credentials: 'same-origin' }); if (!r.ok) throw new Error('Cannot connect to the application.'); this.csrf = (await r.json()).token; }
  async request<T>(path: string, body?: unknown, method = body === undefined ? 'GET' : 'POST'): Promise<T> {
    if (method !== 'GET' && !this.csrf) await this.refreshCsrf();
    const r = await fetch('/api' + path, { method, credentials: 'same-origin', headers: { 'Content-Type': 'application/json', ...(method !== 'GET' ? { 'X-CSRF-TOKEN': this.csrf } : {}) }, ...(body === undefined ? {} : { body: JSON.stringify(body) }) });
    if (!r.ok) { const error = await r.json().catch(() => ({})); throw new Error(r.status === 401 ? 'Sign in failed or your session has expired.' : r.status === 403 ? 'You do not have permission for this action.' : r.status === 429 ? 'Too many attempts. Please wait before trying again.' : error.detail || error.title || 'The request could not be completed.'); }
    return r.status === 204 ? undefined as T : r.json();
  }
}
