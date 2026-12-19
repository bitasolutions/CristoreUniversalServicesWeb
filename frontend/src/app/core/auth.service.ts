import { computed, inject, Injectable, signal } from '@angular/core';
import { Api, ApiError, LoginRequest, Session } from '../api';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly api = inject(Api);
  private readonly current = signal<Session | null>(null);
  readonly session = this.current.asReadonly();
  readonly state = signal<'checking' | 'signed-out' | 'signed-in' | 'unavailable'>('checking');
  readonly busy = signal(false);
  readonly error = signal('');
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
