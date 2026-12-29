import { effect, inject, Injectable, signal, untracked } from '@angular/core';
import { Api, LicenceView } from '../api';
import { AuthService } from './auth.service';

/**
 * Owner 29 Dec 2026: the signed-in company's licence, read after every sign-in and every 10 minutes (so the banner turns
 * amber/red at midnight without a reload). The server enforces view only; this only tells the user.
 */
@Injectable({ providedIn: 'root' })
export class LicenceService {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);
  readonly licence = signal<LicenceView | null>(null);
  /** The grey "active" banner can be closed for this sign-in; amber and red cannot. */
  readonly dismissed = signal(false);

  constructor() {
    // A save refused mid-session (the licence ran out since the last check) turns the banner red at once.
    this.api.licenceRefusals.subscribe(() => void this.refresh());
    effect(onCleanup => {
      const session = this.auth.session();
      untracked(() => { this.licence.set(null); this.dismissed.set(false); });
      if (!session || session.mustChangePassword) return;
      untracked(() => void this.refresh());
      const timer = setInterval(() => void this.refresh(), 10 * 60_000);
      onCleanup(() => clearInterval(timer));
    });
  }

  async refresh(): Promise<void> {
    const session = this.auth.session();
    try {
      const view = await this.api.request<LicenceView>('/licence');
      if (this.auth.session() === session) this.licence.set(view);
    } catch { /* the banner waits for the next check */ }
  }
}
