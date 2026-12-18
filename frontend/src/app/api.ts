import { HttpClient, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { inject, Injectable, InjectionToken } from '@angular/core';
import { firstValueFrom, Subject } from 'rxjs';

export interface TenantSession { id: string; code: string; name: string }
export interface Session { id: number; username: string; permissions: string[]; role: 'admin' | 'user'; tenant: TenantSession; mustChangePassword: boolean }
export interface LoginRequest { tenantCode: string; username: string; password: string }
/** Canonical desktop dbo.estate (estate_no, estate, start_no, charges). */
export interface Estate { id: number; code: string; name: string; startNo: number; charges: number }
export interface EstateInput { code: string; name: string; startNo: number; charges: number }
/** Canonical desktop dbo.customer. houseCode = estate_no (estate code + number); houseNo = gate_house_no. */
export interface Customer {
  id: number; account: string; name: string; mpesaName: string | null; contact1: string; contact2: string; status: string; accountDate: string;
  category: string; estateId: number | null; estateName: string | null; houseCode: string; houseNo: string; road: string | null; paymentPeriod: number | null;
  charges: number; previousPayDate: string | null; currentBalance: number; smsAllowed: boolean; whatsAppAllowed: boolean; firstPaymentMonth: string;
}
/** openingBalance is used on create only. Dates are yyyy-MM-dd. */
export interface CustomerInput {
  name: string; mpesaName: string; contact1: string; contact2: string; status: string; accountDate: string; category: string; estateId: number | null;
  houseNo: string; road: string; paymentPeriod: number; charges: number; previousPayDate: string | null; openingBalance: number;
  smsAllowed: boolean; whatsAppAllowed: boolean; firstPaymentMonth: string;
}
export interface CustomerPage { items: Customer[]; total: number }
export interface CustomerDefaults { nextAccount: string; today: string; firstPaymentMonth: string }

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', { providedIn: 'root', factory: () => '/api' });
export class ApiError extends Error {
  /** detail: the server's own safe validation/conflict message (400/409 only), for display inside the active form. */
  constructor(public readonly status: number, message: string, public readonly detail = '') { super(message); }
}
@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);
  private readonly base = inject(API_BASE_URL);
  private csrf = '';
  private tenantCode: string | null = null;
  private readonly expired = new Subject<void>();
  readonly sessionExpired = this.expired.asObservable();
  clearCsrf(): void { this.csrf = ''; }
  setTenantBinding(code: string | null): void { this.tenantCode = code; this.clearCsrf(); }
  private tenantHeaders(): HttpHeaders {
    return this.tenantCode ? new HttpHeaders({ 'X-Tenant-Code': this.tenantCode }) : new HttpHeaders();
  }
  async refreshCsrf(): Promise<void> {
    this.clearCsrf();
    try {
      const response = await firstValueFrom(this.http.get<{ token: string }>(this.base + '/auth/csrf', { withCredentials: true, headers: this.tenantHeaders() }));
      if (!response?.token || typeof response.token !== 'string') throw new ApiError(503, 'Cannot connect to the application. Please try again.');
      this.csrf = response.token;
    } catch (error) { throw this.failure(error, '/auth/csrf'); }
  }
  async request<T>(path: string, body?: unknown, method = body === undefined ? 'GET' : 'POST'): Promise<T> {
    const unsafe = !['GET', 'HEAD', 'OPTIONS'].includes(method.toUpperCase());
    if (unsafe && !this.csrf) await this.refreshCsrf();
    let headers = path === '/auth/login' ? new HttpHeaders() : this.tenantHeaders();
    if (unsafe) headers = headers.set('X-CSRF-TOKEN', this.csrf);
    try {
      return await firstValueFrom(this.http.request<T>(method, this.base + path, { body, headers, withCredentials: true }));
    } catch (error) { throw this.failure(error, path); }
  }
  private failure(error: unknown, path: string): ApiError {
    if (error instanceof ApiError) return error;
    const status = error instanceof HttpErrorResponse ? error.status : 0;
    if (status === 401 && path !== '/auth/login') { this.setTenantBinding(null); this.expired.next(); }
    const message = status === 401
      ? path === '/auth/login' ? 'Check your company code, username and password. Your account or company may be unavailable.' : 'Your session has ended. Please sign in again.'
      : status === 403 ? 'This action is not permitted in your current workspace. Refresh your session if your company or access has changed.'
      : status === 409 ? 'Your workspace changed. Sign out and sign in again before continuing.'
      : status === 429 ? 'Too many attempts. Please wait a minute before trying again.'
      : status === 400 ? 'The request could not be accepted. Check your entries and try again.'
      : status === 0 || status >= 500 ? 'The application is unavailable. Please try again shortly.'
      : 'The request could not be completed. Please try again.';
    const problem = error instanceof HttpErrorResponse && error.error && typeof error.error === 'object' ? error.error as { title?: unknown; detail?: unknown } : null;
    const detail = typeof problem?.detail === 'string' ? problem.detail : typeof problem?.title === 'string' ? problem.title : '';
    return new ApiError(status, message, status === 400 || status === 409 ? detail.slice(0, 500) : '');
  }
}
