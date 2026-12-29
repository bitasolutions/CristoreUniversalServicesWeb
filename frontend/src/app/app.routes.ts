import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { AuthService } from './core/auth.service';
import { adminGuard, permissionGuard, sessionGuard, superadminGuard } from './core/session.guard';

const invoices = () => import('./features/invoices/invoices-page.component').then(m => m.InvoicesPageComponent);
const billing = () => import('./features/billing/billing-page.component').then(m => m.BillingPageComponent);
const accounts = () => import('./features/accounts/accounts.component').then(m => m.AccountsComponent);
const mpesa = () => import('./features/mpesa/mpesa.component').then(m => m.MpesaComponent);

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [sessionGuard], loadComponent: () => import('./features/home/home.component').then(m => m.HomeComponent), title: 'Home · Cristore Services Management' },
  { path: 'dashboard', canActivate: [sessionGuard, adminGuard], loadComponent: () => import('./features/dashboard/dashboard.component').then(m => m.DashboardComponent), title: 'Dashboard · Cristore Services Management' },
  { path: 'estates', canActivate: [sessionGuard, permissionGuard('estates.read')], loadComponent: () => import('./features/estates/estates.component').then(m => m.EstatesComponent), title: 'Estates · Cristore Services Management' },
  { path: 'customers', pathMatch: 'full', canActivate: [sessionGuard, permissionGuard('customers.read')], loadComponent: () => import('./features/customers/customers.component').then(m => m.CustomersComponent), title: 'Customers · Cristore Services Management' },
  // Billing sections are separate screens under the top menu's Customers › Billing submenu (no tabs).
  { path: 'customers/billing', pathMatch: 'full', canActivate: [sessionGuard, permissionGuard('billing.read')], data: { section: 'monthly' }, loadComponent: billing, title: 'Billing · Month by month · Cristore Services Management' },
  { path: 'customers/billing/collections', canActivate: [sessionGuard, permissionGuard('billing.read')], loadComponent: () => import('./features/billing/collections.component').then(m => m.CollectionsComponent), title: 'Billing · Collections by date · Cristore Services Management' },
  { path: 'customers/billing/who-owes', canActivate: [sessionGuard, permissionGuard('billing.read')], loadComponent: () => import('./features/billing/who-owes.component').then(m => m.WhoOwesComponent), title: 'Billing · Who owes · Cristore Services Management' },
  { path: 'customers/billing/estate-statements', canActivate: [sessionGuard, permissionGuard('billing.read')], loadComponent: () => import('./features/billing/estate-statements.component').then(m => m.EstateStatementsComponent), title: 'Billing · Estate statements · Cristore Services Management' },
  { path: 'customers/billing/payments', canActivate: [sessionGuard, permissionGuard('billing.read')], loadComponent: () => import('./features/billing/payment-entries-page.component').then(m => m.PaymentEntriesPageComponent), title: 'Billing · Payments · Cristore Services Management' },
  { path: 'customers/billing/generate', canActivate: [sessionGuard, permissionGuard('billing.read')], data: { section: 'generate' }, loadComponent: billing, title: 'Billing · Generate · Cristore Services Management' },
  { path: 'customers/billing/runs', canActivate: [sessionGuard, permissionGuard('billing.read')], data: { section: 'runs' }, loadComponent: billing, title: 'Billing · Runs · Cristore Services Management' },
  { path: 'customers/payment-entries', pathMatch: 'full', redirectTo: '/customers/billing/payments' },
  { path: 'customers/invoices', canActivate: [sessionGuard, permissionGuard('invoices.read')], data: { view: 'invoices' }, loadComponent: invoices, title: 'Invoices · Cristore Services Management' },
  { path: 'customers/payments', canActivate: [sessionGuard, permissionGuard('invoices.read')], data: { view: 'payments' }, loadComponent: invoices, title: 'Payments received · Cristore Services Management' },
  { path: 'customers/receivables', canActivate: [sessionGuard, permissionGuard('invoices.read')], data: { view: 'receivables' }, loadComponent: invoices, title: 'Receivables · Cristore Services Management' },
  { path: 'opening-balances', canActivate: [sessionGuard, permissionGuard('opening-balances.read')], loadComponent: () => import('./features/opening-balances/opening-balances.component').then(m => m.OpeningBalancesComponent), title: 'Opening balances · Cristore Services Management' },
  { path: 'sms-reminders', canActivate: [sessionGuard, permissionGuard('billing.read'), permissionGuard('messages.read')], loadComponent: () => import('./features/messages/sms-reminders.component').then(m => m.SmsRemindersComponent), title: 'SMS reminders · Cristore Services Management' },
  { path: 'message-templates', canActivate: [sessionGuard, permissionGuard('messages.read')], loadComponent: () => import('./features/messages/message-templates.component').then(m => m.MessageTemplatesComponent), title: 'Message templates · Cristore Services Management' },
  { path: 'mpesa', pathMatch: 'full', redirectTo: '/mpesa/payments' },
  { path: 'mpesa/payments', canActivate: [sessionGuard, permissionGuard('mpesa.read')], data: { section: 'payments' }, loadComponent: mpesa, title: 'M-Pesa · Payments · Cristore Services Management' },
  { path: 'mpesa/messages', canActivate: [sessionGuard, permissionGuard('mpesa.read')], data: { section: 'messages' }, loadComponent: mpesa, title: 'M-Pesa · Raw messages · Cristore Services Management' },
  // The shell restores the session before routing, so the first allowed Accounts page can be chosen here.
  { path: 'accounts', pathMatch: 'full', redirectTo: () => { const auth = inject(AuthService); return auth.can('expenses.read') ? '/accounts/expenses' : auth.can('services.read') ? '/accounts/services' : '/accounts/money'; } },
  { path: 'accounts/expenses', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'expenses' }, loadComponent: accounts, title: 'Expenses · Cristore Services Management' },
  { path: 'accounts/expense-types', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'types' }, loadComponent: accounts, title: 'Expense types · Cristore Services Management' },
  { path: 'accounts/services', canActivate: [sessionGuard, permissionGuard('services.read')], data: { view: 'services' }, loadComponent: accounts, title: 'Services · Cristore Services Management' },
  { path: 'accounts/income', canActivate: [sessionGuard, permissionGuard('accounts.read')], loadComponent: () => import('./features/money/income.component').then(m => m.IncomeComponent), title: 'Income · Cristore Services Management' },
  { path: 'accounts/profit-loss', canActivate: [sessionGuard, permissionGuard('accounts.read'), permissionGuard('expenses.read')], loadComponent: () => import('./features/money/profit-loss.component').then(m => m.ProfitLossComponent), title: 'Profit & Loss · Cristore Services Management' },
  { path: 'accounts/money', canActivate: [sessionGuard, permissionGuard('accounts.read')], loadComponent: () => import('./features/money/money-accounts.component').then(m => m.MoneyAccountsComponent), title: 'Money accounts · Cristore Services Management' },
  { path: 'suppliers', pathMatch: 'full', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'suppliers' }, loadComponent: accounts, title: 'Suppliers · Cristore Services Management' },
  { path: 'suppliers/payables', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'payables' }, loadComponent: accounts, title: 'Payables · Cristore Services Management' },
  { path: 'users', canActivate: [sessionGuard, permissionGuard('users.manage')], loadComponent: () => import('./features/access/access.component').then(m => m.AccessComponent), title: 'Users and roles · Cristore Services Management' },
  { path: 'help', canActivate: [sessionGuard], loadComponent: () => import('./features/help/user-guide.component').then(m => m.UserGuideComponent), title: 'User guide · Cristore Services Management' },
  { path: 'settings', canActivate: [sessionGuard, permissionGuard('settings.read')], loadComponent: () => import('./features/settings/settings.component').then(m => m.SettingsComponent), title: 'Company settings · Cristore Services Management' },
  { path: 'automation-log', canActivate: [sessionGuard, permissionGuard('settings.read')], loadComponent: () => import('./features/automation/automation-log.component').then(m => m.AutomationLogComponent), title: 'Automation log · Cristore Services Management' },
  { path: 'automation-simulator', canActivate: [sessionGuard, adminGuard], loadComponent: () => import('./features/automation/automation-simulator.component').then(m => m.AutomationSimulatorComponent), title: 'Automation simulator · Cristore Services Management' },
  { path: 'platform/companies', canActivate: [sessionGuard, superadminGuard], loadComponent: () => import('./features/platform/companies.component').then(m => m.CompaniesComponent), title: 'Companies · Cristore Services Management' },
  { path: '**', redirectTo: '' }
];
