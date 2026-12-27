import { effect, inject, Injectable, signal } from '@angular/core';
import { AuthService } from './auth.service';

/** Owner, 27 Dec 2026: sign out after 5 minutes with no mouse, keyboard or touch use, in any tab of this browser. */
export const IDLE_LIMIT_MS = 5 * 60_000;
/** A "Still there?" notice is shown this long before signing out. */
export const IDLE_WARNING_MS = 30_000;
export const LAST_ACTIVITY_KEY = 'cristore.lastActivity';
const ACTIVITY_EVENTS = ['pointerdown', 'pointermove', 'keydown', 'wheel', 'touchstart', 'scroll'] as const;

/**
 * Last use is kept in localStorage so every open tab shares it: working in one tab keeps the others signed in, and a
 * laptop that slept, or a tab reopened later, is checked against the real clock rather than a paused timer.
 * Background refreshes are not user activity, so they never keep a session alive.
 */
@Injectable({ providedIn: 'root' })
export class IdleService {
  private readonly auth = inject(AuthService);
  /** Seconds until sign-out while the warning shows; null otherwise. */
  readonly secondsLeft = signal<number | null>(null);
  private timer: ReturnType<typeof setInterval> | undefined;
  private local = 0;
  private lastWrite = 0;
  private expiring = false;
  private previous = this.auth.state();
  private readonly onActivity = () => this.touch();

  constructor() {
    effect(() => {
      const state = this.auth.state();
      // Coming from "checking" means a session restored on load or refresh; from "signed-out" it is a fresh sign-in.
      const restored = this.previous === 'checking';
      this.previous = state;
      if (state === 'signed-in') this.start(restored); else this.stop();
    });
  }

  /** Any use of the page: resets the clock (stored at most every 2 s) and closes the warning. */
  touch(now = Date.now()): void {
    if (this.expiring) return;
    this.local = now;
    if (now - this.lastWrite >= 2000 || this.secondsLeft() !== null) {
      this.lastWrite = now;
      try { localStorage.setItem(LAST_ACTIVITY_KEY, String(now)); } catch { /* storage blocked: this tab's own clock still works */ }
    }
    this.secondsLeft.set(null);
  }

  /** Once a second: show the warning in the last 30 seconds, sign out at 5 minutes. */
  check(now = Date.now()): void {
    const idle = now - this.lastActivity();
    if (idle >= IDLE_LIMIT_MS) { void this.expire(); return; }
    const left = IDLE_LIMIT_MS - idle;
    this.secondsLeft.set(left <= IDLE_WARNING_MS ? Math.ceil(left / 1000) : null);
  }

  private start(restored: boolean): void {
    if (this.timer) return;
    this.local = 0;
    // A restored session whose last use is past the limit (tab reopened, laptop woke) is signed out at once.
    if (restored && this.stored() > 0 && Date.now() - this.stored() >= IDLE_LIMIT_MS) { void this.expire(); return; }
    this.lastWrite = 0;
    this.touch();
    for (const name of ACTIVITY_EVENTS) window.addEventListener(name, this.onActivity, { passive: true, capture: true });
    this.timer = setInterval(() => this.check(), 1000);
  }

  private stop(): void {
    if (this.timer) clearInterval(this.timer);
    this.timer = undefined;
    for (const name of ACTIVITY_EVENTS) window.removeEventListener(name, this.onActivity, { capture: true });
    this.secondsLeft.set(null);
  }

  private stored(): number {
    try { return Number(localStorage.getItem(LAST_ACTIVITY_KEY)) || 0; } catch { return 0; }
  }

  private lastActivity(): number { return Math.max(this.stored(), this.local); }

  private async expire(): Promise<void> {
    if (this.expiring) return;
    this.expiring = true;
    this.stop();
    try { await this.auth.signOutIdle(); }
    finally {
      this.expiring = false;
      try { localStorage.removeItem(LAST_ACTIVITY_KEY); } catch { /* ignore */ }
    }
  }
}
