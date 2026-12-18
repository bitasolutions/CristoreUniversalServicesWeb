import { Component, effect, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { LoginComponent } from './features/login/login.component';
import { DialogHostComponent } from './shared/dialog-host.component';
import { DialogService } from './shared/dialog.service';
import { PasswordDialogComponent } from './features/login/password-dialog.component';
import { IconComponent } from './shared/icon.component';

@Component({ selector: 'app-root', imports: [RouterLink, RouterLinkActive, RouterOutlet, LoginComponent, DialogHostComponent, IconComponent, PasswordDialogComponent], templateUrl: './app.html', styleUrl: './app.css' })
export class App {
  readonly auth = inject(AuthService);
  readonly dialogs = inject(DialogService);
  readonly signingOut = signal(false);
  readonly changingPassword = signal(false);
  private readonly router = inject(Router);
  constructor() {
    effect(() => {
      if (!this.auth.session()) this.dialogs.reset();
      else void this.router.navigateByUrl('/', { onSameUrlNavigation: 'reload' });
    });
    void this.auth.restore();
  }
  showAccess(): void {
    const session = this.auth.session(); if (!session) return;
    this.dialogs.showMessage('My account', `Company: ${session.tenant.name}\nCompany code: ${session.tenant.code}\nUsername: ${session.username}\nRole: ${session.role === 'admin' ? 'Admin' : 'User'}`);
  }
  closeAccountMenu(menu: HTMLDetailsElement): void {
    menu.open = false;
    menu.querySelector('summary')?.focus();
  }
  async signOut(): Promise<void> {
    if (this.signingOut() || this.auth.busy()) return;
    this.signingOut.set(true);
    try {
      if (!await this.dialogs.confirm('Sign out', 'Sign out of this company workspace?', 'Sign out', 'Cancel')) return;
      if (!await this.auth.logout()) this.dialogs.showMessage('Could not sign out', this.auth.error());
    } finally { this.signingOut.set(false); }
  }
}
