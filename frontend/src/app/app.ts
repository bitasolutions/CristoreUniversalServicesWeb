import { Component, computed, effect, inject, signal, viewChild } from '@angular/core';
import { NavigationCancel, NavigationEnd, NavigationError, NavigationStart, Router, RouterLink, RouterOutlet } from '@angular/router';
import { AppBarComponent, MenuComponent, MenuEventArgs, MenuItemModel } from '@syncfusion/ej2-angular-navigations';
import { AuthService } from './core/auth.service';
import { AutomationService } from './features/automation/automation.service';
import { LoginComponent } from './features/login/login.component';
import { DialogHostComponent } from './shared/dialog-host.component';
import { DialogService } from './shared/dialog.service';
import { PasswordDialogComponent } from './features/login/password-dialog.component';
import { IconComponent, IconName } from './shared/icon.component';
import { DialogComponent } from './shared/dialog.component';
import { IdleService } from './core/idle.service';

/** A screen (route and the permission that shows it) or a group of screens (a submenu). */
interface NavItem { label: string; icon?: IconName; route?: string; grant?: string; allGrants?: string[]; items?: NavItem[]; /** Admins only (M23). */ admin?: boolean; /** Only when the API runs the simulator (Development). */ simulator?: boolean; /** Peter (superadmin) only. */ superadmin?: boolean }
/** A Syncfusion menu item with the icon the item template draws. */
type TopMenuItem = MenuItemModel & { icon?: IconName; items?: TopMenuItem[] };

/**
 * Top menu (owner, 21 Dec 2026): a Syncfusion Menu bar in an AppBar. A heading with several screens opens a submenu (Customers ›
 * Billing has its own); a heading left with one screen is a plain item. Items the user may not open are not shown.
 */
const NAVIGATION: NavItem[] = [
  { label: 'Home', icon: 'home', route: '/' },
  { label: 'Dashboard', icon: 'dashboard', route: '/dashboard', admin: true },
  { label: 'Estates', icon: 'estates', route: '/estates', grant: 'estates.read' },
  { label: 'Customers', icon: 'customers', items: [
    { label: 'Customers', route: '/customers', grant: 'customers.read' },
    { label: 'Billing', items: [
      { label: 'Month by month', route: '/customers/billing', grant: 'billing.read' },
      { label: 'Payments', route: '/customers/billing/payments', grant: 'billing.read' },
      { label: 'Who owes', route: '/customers/billing/who-owes', grant: 'billing.read' },
      { label: 'Collections by date', route: '/customers/billing/collections', grant: 'billing.read' },
      { label: 'Estate statements', route: '/customers/billing/estate-statements', grant: 'billing.read' },
      { label: 'Generate a year', route: '/customers/billing/generate', grant: 'billing.read' },
      { label: 'Runs', route: '/customers/billing/runs', grant: 'billing.read' }] },
    { label: 'Invoices', route: '/customers/invoices', grant: 'invoices.read' },
    { label: 'Payments received', route: '/customers/payments', grant: 'invoices.read' },
    { label: 'Receivables', route: '/customers/receivables', grant: 'invoices.read' }] },
  { label: 'Opening balances', icon: 'balance', route: '/opening-balances', grant: 'opening-balances.read' },
  { label: 'Messages', icon: 'messages', items: [
    { label: 'Message templates', route: '/message-templates', grant: 'messages.read' },
    { label: 'SMS debt reminders', route: '/sms-reminders', allGrants: ['billing.read', 'messages.read'] }] },
  { label: 'M-Pesa', icon: 'mpesa', items: [
    { label: 'Payments', route: '/mpesa/payments', grant: 'mpesa.read' },
    { label: 'Raw messages', route: '/mpesa/messages', grant: 'mpesa.read' }] },
  { label: 'Accounts', icon: 'charges', items: [
    { label: 'Expenses', route: '/accounts/expenses', grant: 'expenses.read' },
    { label: 'Expense types', route: '/accounts/expense-types', grant: 'expenses.read' },
    { label: 'Services', route: '/accounts/services', grant: 'services.read' },
    { label: 'Money accounts', route: '/accounts/money', grant: 'accounts.read' },
    { label: 'Income', route: '/accounts/income', grant: 'accounts.read' },
    { label: 'Profit & Loss', route: '/accounts/profit-loss', allGrants: ['accounts.read', 'expenses.read'] }] },
  { label: 'Suppliers', icon: 'supplier', items: [
    { label: 'Suppliers', route: '/suppliers', grant: 'expenses.read' },
    { label: 'Payables', route: '/suppliers/payables', grant: 'expenses.read' }] },
  { label: 'Users', icon: 'users', route: '/users', grant: 'users.manage' },
  { label: 'Settings', icon: 'settings', items: [
    { label: 'Company settings', route: '/settings', grant: 'settings.read' },
    { label: 'Automation log', route: '/automation-log', grant: 'settings.read' },
    { label: 'Automation simulator', route: '/automation-simulator', admin: true, simulator: true },
    // Peter only. Under Settings rather than its own top item, so the top menu still fits at 1280 px.
    { label: 'Companies (all)', route: '/platform/companies', superadmin: true }] }
];

@Component({
  selector: 'app-root', imports: [RouterLink, RouterOutlet, AppBarComponent, MenuComponent, LoginComponent, DialogHostComponent, DialogComponent, IconComponent, PasswordDialogComponent],
  templateUrl: './app.html', styleUrl: './app.css'
})
export class App {
  readonly auth = inject(AuthService);
  /** Signs out after 5 minutes without use; its warning is drawn in app.html. */
  readonly idle = inject(IdleService);
  readonly dialogs = inject(DialogService);
  readonly signingOut = signal(false);
  readonly changingPassword = signal(false);
  private readonly router = inject(Router);
  private readonly menu = viewChild<MenuComponent>('menu');
  /** The current address without query or fragment: marks the menu items on the way to it. */
  private readonly url = signal('/');
  /** Small screens get the menu folded behind one button (Syncfusion hamburger mode). */
  private readonly narrowQuery = window.matchMedia('(max-width: 1200px)');
  readonly narrow = signal(this.narrowQuery.matches);
  /** True from a click on a screen until it has opened: shows the progress bar and blocks repeat clicks. */
  readonly navigating = signal(false);
  /** Shown only when opening takes a moment, so quick changes do not flicker. */
  readonly slowNavigation = signal(false);
  private slowTimer: ReturnType<typeof setTimeout> | undefined;
  /** The automation simulator exists only in Development; its menu item waits for the API to say so. */
  private readonly simulatorAvailable = signal(false);
  private readonly automation = inject(AutomationService);
  readonly menuItems = computed<TopMenuItem[]>(() => {
    this.auth.session(); this.simulatorAvailable();
    return NAVIGATION.map(n => this.allowed(n)).filter((n): n is TopMenuItem => n !== null);
  });

  constructor() {
    effect(() => {
      if (!this.auth.session()) this.dialogs.reset();
      else void this.router.navigateByUrl('/', { onSameUrlNavigation: 'reload' });
    });
    effect(() => {
      const admin = !!this.auth.session() && this.auth.isAdmin();
      if (!admin) { this.simulatorAvailable.set(false); return; }
      void this.automation.simulatorAvailable().then(ok => this.simulatorAvailable.set(ok));
    });
    this.router.events.subscribe(event => {
      if (event instanceof NavigationStart) {
        this.navigating.set(true); clearTimeout(this.slowTimer);
        this.slowTimer = setTimeout(() => this.slowNavigation.set(this.navigating()), 300);
        return;
      }
      if (event instanceof NavigationEnd || event instanceof NavigationCancel || event instanceof NavigationError) {
        clearTimeout(this.slowTimer); this.navigating.set(false); this.slowNavigation.set(false);
      }
      if (!(event instanceof NavigationEnd)) return;
      this.url.set(event.urlAfterRedirects.split(/[?#]/)[0] || '/');
      this.markActive();
    });
    this.narrowQuery.addEventListener('change', e => this.narrow.set(e.matches));
    void this.auth.restore();
  }

  /** The item as the user may see it: screens they lack the permission for are dropped, and a top heading left with one screen becomes that screen. */
  private allowed(n: NavItem, top = true): TopMenuItem | null {
    if (n.route) return (!n.superadmin || this.auth.session()?.superadmin === true) && (!n.admin || this.auth.isAdmin()) && (!n.simulator || this.simulatorAvailable()) && (!n.grant || this.auth.can(n.grant)) && (!n.allGrants || n.allGrants.every(p => this.auth.can(p))) ? { id: n.route, text: n.label, icon: n.icon } : null;
    const items = (n.items ?? []).map(i => this.allowed(i, false)).filter((i): i is TopMenuItem => i !== null);
    if (items.length === 0) return null;
    if (top && items.length === 1 && !items[0].items) return { ...items[0], icon: n.icon };
    return { id: `menu:${n.label}`, text: n.label, icon: n.icon, items };
  }

  /** The icon of a top-level item, looked up by id (the menu keeps only its own item fields). */
  iconFor(id: string | undefined): IconName | null { return this.menuItems().find(i => i.id === id)?.icon ?? null; }

  /** Opens a screen; a heading only opens its submenu. */
  go(args: MenuEventArgs): void {
    const id = args.item.id ?? '';
    if (this.navigating()) return;
    if (id.startsWith('/') && !args.item.items?.length) void this.router.navigateByUrl(id);
  }

  /** Highlights the screen shown and the headings that lead to it, as each item is drawn. */
  itemRendered(args: MenuEventArgs): void { args.element.classList.toggle('nav-active', this.leadsHere(args.item as TopMenuItem)); }

  private leadsHere(item: TopMenuItem): boolean {
    return item.id === this.url() || (item.items ?? []).some(i => this.leadsHere(i));
  }

  /** Top-level items stay drawn across navigation, so their highlight is updated here (submenus are drawn fresh when opened). */
  private markActive(): void {
    const element = this.menu()?.element; if (!element) return;
    const byId = new Map(this.menuItems().map(i => [i.id, i]));
    element.querySelectorAll<HTMLElement>('li.e-menu-item').forEach(li => {
      const item = byId.get(li.id); if (item) li.classList.toggle('nav-active', this.leadsHere(item));
    });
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
