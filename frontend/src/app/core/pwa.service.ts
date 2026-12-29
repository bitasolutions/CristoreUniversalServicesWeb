import { DOCUMENT } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { SwUpdate } from '@angular/service-worker';
import { firstValueFrom } from 'rxjs';
import { APP_VERSION } from '../version';

interface InstallPrompt extends Event {
  prompt(): Promise<void>;
  userChoice: Promise<{ outcome: 'accepted' | 'dismissed' }>;
}

const CHECK_EVERY_MS = 30 * 60 * 1000;

/**
 * Installable app and updates (pattern from the Salon/Spa PwaService). A newer build is announced, never applied by itself: a
 * half-filled form must not be lost. Two signals: the service worker has downloaded a new version, or /api/version reports a
 * different version than this build (covers development builds without a service worker).
 */
@Injectable({ providedIn: 'root' })
export class PwaService {
  private readonly window = inject(DOCUMENT).defaultView;
  private readonly http = inject(HttpClient);
  private readonly updates = inject(SwUpdate, { optional: true });
  private readonly destroy = inject(DestroyRef);
  private readonly prompt = signal<InstallPrompt | null>(null);
  readonly version = APP_VERSION;
  readonly installed = signal(this.isStandalone());
  /** The newer version to offer, e.g. "3.0.0.0002"; '' = none (or a newer build whose number is not known yet). */
  readonly available = signal<string | null>(null);
  readonly reloading = signal(false);
  readonly canInstall = computed(() => !this.installed() && this.prompt() !== null);

  constructor() {
    this.listen('beforeinstallprompt', (event) => {
      if (this.installed()) return;
      event.preventDefault();
      this.prompt.set(event as InstallPrompt);
    });
    this.listen('appinstalled', () => { this.installed.set(true); this.prompt.set(null); });
    if (this.updates?.isEnabled) {
      const subscription = this.updates.versionUpdates.subscribe((event) => {
        if (event.type === 'VERSION_READY') void this.checkServer(true);
      });
      this.destroy.onDestroy(() => subscription.unsubscribe());
    }
    void this.checkServer(false);
    const timer = this.window?.setInterval(() => {
      void this.checkServer(false);
      if (this.updates?.isEnabled) void this.updates.checkForUpdate().catch(() => undefined);
    }, CHECK_EVERY_MS);
    this.destroy.onDestroy(() => this.window?.clearInterval(timer));
  }

  /** ready: the service worker already holds a new build, so announce it even if the number cannot be read. */
  private async checkServer(ready: boolean): Promise<void> {
    try {
      const { version } = await firstValueFrom(this.http.get<{ version: string }>('/api/version'));
      if (version && version !== APP_VERSION) this.available.set(version);
      else if (ready) this.available.set('');
    } catch {
      if (ready) this.available.set('');
    }
  }

  async reload(): Promise<void> {
    if (this.reloading()) return;
    this.reloading.set(true);
    try { if (this.updates?.isEnabled) await this.updates.activateUpdate(); } catch { /* reload anyway */ }
    this.window?.location.reload();
  }

  async install(): Promise<void> {
    const prompt = this.prompt();
    if (!prompt || this.installed()) return;
    try {
      await prompt.prompt();
      if ((await prompt.userChoice).outcome === 'accepted') this.installed.set(true);
    } catch { /* the browser menu still offers Install */ }
    finally { this.prompt.set(null); }
  }

  private isStandalone(): boolean {
    return this.window?.matchMedia('(display-mode: standalone)').matches === true ||
      (this.window?.navigator as (Navigator & { standalone?: boolean }) | undefined)?.standalone === true;
  }
  private listen(name: string, listener: EventListener): void {
    this.window?.addEventListener(name, listener);
    this.destroy.onDestroy(() => this.window?.removeEventListener(name, listener));
  }
}
