import { Component, computed, effect, inject, signal } from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';
import { LoginComponent } from './features/login/login.component';
import { DialogHostComponent } from './shared/dialog-host.component';
import { DialogService } from './shared/dialog.service';
import { PasswordDialogComponent } from './features/login/password-dialog.component';
import { IconComponent, IconName } from './shared/icon.component';

interface NavItem { label: string; route: string; grant: string }
interface NavEntry { label: string; icon: IconName; items: NavItem[] }

/** Top menu (owner, 19 Dec 2026): a heading with several screens opens a dropdown; a heading with one screen is a plain link. */
const NAVIGATION: NavEntry[] = [
  { label: 'Estates', icon: 'estates', items: [{ label: 'Estates', route: '/estates', grant: 'estates.read' }] },
  { label: 'Customers', icon: 'customers', items: [
    { label: 'Customers', route: '/customers', grant: 'customers.read' },
    { label: 'Billing', route: '/customers/billing', grant: 'billing.read' },
    { label: 'Invoices', route: '/customers/invoices', grant: 'invoices.read' },
    { label: 'Payments received', route: '/customers/payments', grant: 'invoices.read' },
    { label: 'Receivables', route: '/customers/receivables', grant: 'invoices.read' }] },
  { label: 'Opening balances', icon: 'balance', items: [{ label: 'Opening balances', route: '/opening-balances', grant: 'opening-balances.read' }] },
  { label: 'Messages', icon: 'messages', items: [{ label: 'Messages', route: '/message-templates', grant: 'messages.read' }] },
  { label: 'M-Pesa', icon: 'mpesa', items: [{ label: 'M-Pesa', route: '/mpesa', grant: 'mpesa.read' }] },
  { label: 'Accounts', icon: 'charges', items: [
    { label: 'Expenses', route: '/accounts/expenses', grant: 'expenses.read' },
    { label: 'Expense types', route: '/accounts/expense-types', grant: 'expenses.read' },
    { label: 'Services', route: '/accounts/services', grant: 'services.read' },
    { label: 'Money accounts', route: '/accounts/money', grant: 'accounts.read' },
    { label: 'Income', route: '/accounts/income', grant: 'accounts.read' }] },
  { label: 'Suppliers', icon: 'supplier', items: [
    { label: 'Suppliers', route: '/suppliers', grant: 'expenses.read' },
    { label: 'Payables', route: '/suppliers/payables', grant: 'expenses.read' }] },
  { label: 'Users', icon: 'users', items: [{ label: 'Users', route: '/users', grant: 'users.manage' }] },
  { label: 'Settings', icon: 'settings', items: [{ label: 'Settings', route: '/settings', grant: 'settings.read' }] }
];

@Component({
  selector: 'app-root', imports: [RouterLink, RouterLinkActive, RouterOutlet, LoginComponent, DialogHostComponent, IconComponent, PasswordDialogComponent], templateUrl: './app.html', styleUrl: './app.css',
  host: { '(document:click)': 'closeMenuOutside($event)', '(document:keydown.escape)': 'openMenu.set(null)' }
})
export class App {
  readonly auth = inject(AuthService);
  readonly dialogs = inject(DialogService);
  readonly signingOut = signal(false);
  readonly changingPassword = signal(false);
  /** Label of the open top-menu dropdown, if any. */
  readonly openMenu = signal<string | null>(null);
  readonly navigation = computed(() => {
    return NAVIGATION.map(entry => ({ ...entry, items: entry.items.filter(item => this.auth.can(item.grant)) })).filter(entry => entry.items.length > 0);
  });
  private readonly router = inject(Router);
  constructor() {
    effect(() => {
      if (!this.auth.session()) this.dialogs.reset();
      else void this.router.navigateByUrl('/', { onSameUrlNavigation: 'reload' });
    });
    this.router.events.subscribe(event => { if (event instanceof NavigationEnd) this.openMenu.set(null); });
    void this.auth.restore();
  }
  closeMenuOutside(event: MouseEvent): void {
    if (this.openMenu() && !(event.target as Element | null)?.closest?.('.nav-group')) this.openMenu.set(null);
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
