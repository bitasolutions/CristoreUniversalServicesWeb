import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { IconComponent, IconName } from '../../shared/icon.component';

@Component({
  selector: 'app-home', imports: [IconComponent, RouterLink], host: { class: 'workspace-screen' },
  template: `
    <header class="screen-heading">
      <h1>Hello, <strong>{{ auth.session()?.username }}</strong></h1>
      <p>Welcome to {{ auth.session()?.tenant?.name }}. Select an available module to get started.</p>
    </header>
    <div class="screen-content" tabindex="0" aria-label="Workspace modules">
      <section class="module-grid" aria-label="Modules">
        <button type="button" class="module-card module-card-active" (click)="showAccess()">
          <app-icon name="access" class="module-icon" />
          <h2>My access</h2><p>View your company, account and access permissions.</p><span class="module-status available">Available</span>
        </button>
        @for (module of modules(); track module.name) {
          @if (module.route) {
            <a class="module-card module-card-active" [routerLink]="module.route">
              <app-icon [name]="module.icon" class="module-icon" />
              <h2>{{ module.name }}</h2><p>{{ module.description }}</p><span class="module-status available">Available</span>
            </a>
          } @else {
          <article class="module-card module-card-pending" [attr.aria-label]="module.name + ' — not yet available'">
            <app-icon [name]="module.icon" class="module-icon" />
            <h2>{{ module.name }}</h2><p>{{ module.description }}</p><span class="module-status">Not yet available</span>
          </article>
          }
        }
      </section>
    </div>
  `
})
export class HomeComponent {
  readonly auth = inject(AuthService);
  private readonly dialogs = inject(DialogService);
  readonly modules = computed(() => ([
    { name: 'Estates', icon: 'estates' as IconName, description: 'Manage the estates your company serves.', grants: ['estates.read', 'estates.write'], route: '/estates' },
    { name: 'Customers', icon: 'customers' as IconName, description: 'Register and manage customers by estate; invoice credit customers, receive their payments and see invoice receivables.', grants: ['customers.read', 'customers.write', 'invoices.read', 'invoices.write', 'payments.receive'], open: ['customers.read'], route: '/customers' },
    { name: 'Billing', icon: 'balance' as IconName, description: 'Each customer\'s year month by month: generate a year, receive payments for a month, change charges, print and export to Excel.', grants: ['billing.read', 'billing.generate', 'billing.payments', 'billing.reverse', 'billing.edit'], route: '/customers/billing' },
    { name: 'Who owes', icon: 'balance' as IconName, description: 'View current billing balances by estate and payment period; print or export the filtered report.', grants: ['billing.read'], route: '/customers/billing/who-owes' },
    { name: 'Estate statements', icon: 'balance' as IconName, description: 'Preview saved yearly statements by estate and print complete customer statements in one PDF.', grants: ['billing.read'], route: '/customers/billing/estate-statements' },
    { name: 'Billing payments', icon: 'balance' as IconName, description: 'Recent regular payments and month changes with the mode of payment: print receipts, totals by mode, Excel.', grants: ['billing.read'], route: '/customers/billing/payments' },
    { name: 'Opening balances', icon: 'balance' as IconName, description: 'Correct yearly opening balances and charges, with a reason.', grants: ['opening-balances.read', 'opening-balances.write'], route: '/opening-balances' },
    { name: 'SMS reminders', icon: 'messages' as IconName, description: 'Preview current-year debt reminders, confirm sending and review saved results.', grants: ['billing.read', 'messages.read'], all: true, route: '/sms-reminders' },
    { name: 'Message templates', icon: 'messages' as IconName, description: 'Build the SMS templates sent to customers, with placeholders.', grants: ['messages.read', 'messages.write'], route: '/message-templates' },
    { name: 'M-Pesa', icon: 'mpesa' as IconName, description: 'Received M-Pesa payments and raw messages, with Excel export.', grants: ['mpesa.read', 'mpesa.delete'], route: '/mpesa/payments' },
    { name: 'Accounts', icon: 'charges' as IconName, description: 'Expenses and bills, expense types, the services price list and money accounts (petty cash, mobile money, banks).', grants: ['expenses.read', 'services.read', 'accounts.read', 'expenses.write', 'expenses.pay', 'services.write', 'accounts.write'], open: ['expenses.read', 'services.read', 'accounts.read'], route: '/accounts' },
    { name: 'Suppliers', icon: 'supplier' as IconName, description: 'Suppliers and payables: the bills you owe, with Pay.', grants: ['expenses.read', 'expenses.write', 'expenses.pay'], route: '/suppliers' },
    { name: 'Users and roles', icon: 'users' as IconName, description: 'Add users, give roles and permissions, reset passwords.', grants: ['users.manage'], route: '/users' },
    { name: 'Company settings', icon: 'settings' as IconName, description: 'Company header and logo, WhatsApp, M-Pesa and SMS settings.', grants: ['settings.read', 'settings.write'], route: '/settings' }
  ]).filter(module => (module as { all?: boolean }).all ? module.grants.every(grant => this.auth.can(grant)) : module.grants.some(grant => this.auth.can(grant)))
    // A card opens its module only when the session can read it; write-only grants show it as unavailable.
    .map(module => ({ ...module, route: module.route && ((module as { open?: string[] }).open ?? [module.grants[0]]).some(g => this.auth.can(g)) ? module.route : '' })));

  showAccess(): void {
    const session = this.auth.session(); if (!session) return;
    this.dialogs.showMessage('My access', [
      `Company: ${session.tenant.name}`, `Company code: ${session.tenant.code}`, `Username: ${session.username}`,
      `Role: ${session.role === 'admin' ? 'Admin' : session.role === 'user' ? 'User' : 'Custom role'}`, '',
      session.role === 'admin' ? 'Full access to available modules in your company. Individual permission grants are not required.'
        : session.permissions.length ? 'Assigned permissions:\n' + session.permissions.join('\n') : 'No action permissions have been assigned. Contact your administrator if you need access.'
    ].join('\n'));
  }
}
