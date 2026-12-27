import { computed, inject, Injectable, signal } from '@angular/core';
import { Api, ApiError, LoginRequest, Session } from '../api';

const COMPANY_KEY = 'cristore.companyCode';
const COMPANY_NAME_KEY = 'cristore.companyName';
const storedName = (): string => { try { return localStorage.getItem(COMPANY_NAME_KEY) ?? ''; } catch { return ''; } };

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(Api);
  private readonly current = signal<Session | null>(null);
  readonly session = this.current.asReadonly();
  readonly state = signal<'checking' | 'signed-out' | 'signed-in' | 'unavailable'>('checking');
  readonly busy = signal(false);
  readonly error = signal('');
  /** Username of an idle sign-out: the sign-in screen keeps it and puts the cursor in the password box (owner, 27 Dec 2026). */
  readonly idleUsername = signal('');
  /** Name of the remembered company, shown in the top bar on the sign-in screen. */
  readonly companyName = signal(storedName());
  readonly isAdmin = computed(() => this.current()?.role === 'admin');

  constructor() {
    this.api.sessionExpired.subscribe(() => {
      this.current.set(null); this.state.set('signed-out');
      this.error.set('Your session has ended. Please sign in again.');
    });
  }
  can(permission: string): boolean {
    const session = this.current();
    return !!session && (session.role === 'admin' || session.permissions.includes(permission));
  }
  async restore(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true); this.state.set('checking'); this.error.set('');
    // Explicit refresh/restoration may adopt the current server cookie. Old screens are unmounted first.
    this.api.setTenantBinding(null);
    try {
      const session = this.validate(await this.api.request<Session>('/auth/me'));
      this.api.setTenantBinding(session.tenant.code);
      await this.api.refreshCsrf();
      this.current.set(session); this.state.set('signed-in');
    } catch (error) {
      this.current.set(null);
      this.api.setTenantBinding(null);
      if (error instanceof ApiError && error.status === 401) { this.state.set('signed-out'); this.error.set(''); }
      else { this.state.set('unavailable'); this.error.set(this.message(error)); }
    } finally { this.busy.set(false); }
  }
  async login(request: LoginRequest): Promise<boolean> {
    if (this.busy() || this.current()) return false;
    this.busy.set(true); this.error.set('');
    try {
      await this.api.refreshCsrf();
      const session = this.validate(await this.api.request<Session>('/auth/login', {
        tenantCode: request.tenantCode.trim().toLowerCase(), username: request.username.trim(), password: request.password
      }));
      this.api.setTenantBinding(session.tenant.code);
      this.rememberCompany(session.tenant.code, session.tenant.name);
      this.idleUsername.set('');
      this.current.set(session); this.state.set('signed-in');
      // Login has committed: never retry it because the following CSRF fetch failed.
      try { await this.api.refreshCsrf(); }
      catch {
        this.api.clearCsrf();
        this.error.set(this.current() ? 'You are signed in. The connection was interrupted; refresh your session before continuing.' : 'Your session has ended. Please sign in again.');
      }
      return this.current() !== null;
    } catch (error) { this.error.set(this.message(error)); return false; }
    finally { this.busy.set(false); }
  }
  async logout(): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true); this.error.set('');
    try {
      await this.api.refreshCsrf(); await this.api.request<void>('/auth/logout', {});
      this.current.set(null); this.api.setTenantBinding(null); this.state.set('signed-out'); return true;
    } catch (error) {
      if (error instanceof ApiError && error.status === 401) return true;
      this.error.set(this.message(error)); return false;
    } finally { this.busy.set(false); }
  }
  /**
   * Idle sign-out (IdleService): the screen is cleared even when the server cannot be reached, so an unattended browser
   * never stays open; the server cookie is ended when the call gets through.
   */
  async signOutIdle(): Promise<void> {
    const username = this.current()?.username; if (!username) return;
    this.idleUsername.set(username);
    try { await this.api.refreshCsrf(); await this.api.request<void>('/auth/logout', {}); } catch { /* signed out locally anyway */ }
    this.current.set(null); this.api.setTenantBinding(null); this.state.set('signed-out');
    this.error.set('You were signed out after 5 minutes without activity.');
  }
  /** The company code of the last successful sign-in in this browser (owner: kept locked on the sign-in screen). */
  rememberedCompany(): string {
    try { return localStorage.getItem(COMPANY_KEY) ?? ''; } catch { return ''; }
  }
  forgetCompany(): void {
    try { localStorage.removeItem(COMPANY_KEY); localStorage.removeItem(COMPANY_NAME_KEY); } catch { /* ignore */ }
    this.companyName.set('');
  }
  private rememberCompany(code: string, name: string): void {
    try { localStorage.setItem(COMPANY_KEY, code); localStorage.setItem(COMPANY_NAME_KEY, name); } catch { /* ignore */ }
    this.companyName.set(name);
  }
  async changePassword(currentPassword: string, newPassword: string): Promise<boolean> {
    if (this.busy()) return false;
    this.busy.set(true); this.error.set('');
    try {
      await this.api.request<void>('/auth/change-password', { currentPassword, newPassword });
      this.current.set(null); this.api.setTenantBinding(null); this.state.set('signed-out');
      this.error.set('Password changed. Sign in with your new password.'); return true;
    } catch (error) { this.error.set(this.message(error)); return false; }
    finally { this.busy.set(false); }
  }
  private validate(session: Session): Session {
    if (!session?.tenant?.id || !session.tenant.code || !session.tenant.name || !session.username ||
      !Array.isArray(session.permissions) || typeof session.role !== 'string' || !session.role.trim())
      throw new ApiError(503, 'The sign-in service needs updating. Please contact your administrator.');
    return session;
  }
  private message(error: unknown): string { return error instanceof ApiError ? error.message : 'The application is unavailable. Please try again.'; }
}
