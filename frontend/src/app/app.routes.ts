import { inject } from '@angular/core';
import { Routes } from '@angular/router';
import { AuthService } from './core/auth.service';
import { permissionGuard, sessionGuard } from './core/session.guard';

const accounts = () => import('./features/accounts/accounts.component').then(m => m.AccountsComponent);

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [sessionGuard], loadComponent: () => import('./features/home/home.component').then(m => m.HomeComponent), title: 'Home · Cristore Services Management' },
  { path: 'estates', canActivate: [sessionGuard, permissionGuard('estates.read')], loadComponent: () => import('./features/estates/estates.component').then(m => m.EstatesComponent), title: 'Estates · Cristore Services Management' },
  { path: 'customers', pathMatch: 'full', canActivate: [sessionGuard, permissionGuard('customers.read')], loadComponent: () => import('./features/customers/customers.component').then(m => m.CustomersComponent), title: 'Customers · Cristore Services Management' },
  { path: 'customers/receivables', canActivate: [sessionGuard, permissionGuard('customers.read')], data: { view: 'receivables' }, loadComponent: accounts, title: 'Receivables · Cristore Services Management' },
  { path: 'opening-balances', canActivate: [sessionGuard, permissionGuard('opening-balances.read')], loadComponent: () => import('./features/opening-balances/opening-balances.component').then(m => m.OpeningBalancesComponent), title: 'Opening balances · Cristore Services Management' },
  { path: 'message-templates', canActivate: [sessionGuard, permissionGuard('messages.read')], loadComponent: () => import('./features/messages/message-templates.component').then(m => m.MessageTemplatesComponent), title: 'Message templates · Cristore Services Management' },
  { path: 'mpesa', canActivate: [sessionGuard, permissionGuard('mpesa.read')], loadComponent: () => import('./features/mpesa/mpesa.component').then(m => m.MpesaComponent), title: 'M-Pesa · Cristore Services Management' },
  // The shell restores the session before routing, so the first allowed Accounts page can be chosen here.
  { path: 'accounts', pathMatch: 'full', redirectTo: () => inject(AuthService).can('expenses.read') ? '/accounts/expenses' : '/accounts/services' },
  { path: 'accounts/expenses', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'expenses' }, loadComponent: accounts, title: 'Expenses · Cristore Services Management' },
  { path: 'accounts/expense-types', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'types' }, loadComponent: accounts, title: 'Expense types · Cristore Services Management' },
  { path: 'accounts/services', canActivate: [sessionGuard, permissionGuard('services.read')], data: { view: 'services' }, loadComponent: accounts, title: 'Services · Cristore Services Management' },
  { path: 'suppliers', pathMatch: 'full', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'suppliers' }, loadComponent: accounts, title: 'Suppliers · Cristore Services Management' },
  { path: 'suppliers/payables', canActivate: [sessionGuard, permissionGuard('expenses.read')], data: { view: 'payables' }, loadComponent: accounts, title: 'Payables · Cristore Services Management' },
  { path: 'users', canActivate: [sessionGuard, permissionGuard('users.manage')], loadComponent: () => import('./features/access/access.component').then(m => m.AccessComponent), title: 'Users and roles · Cristore Services Management' },
  { path: 'settings', canActivate: [sessionGuard, permissionGuard('settings.read')], loadComponent: () => import('./features/settings/settings.component').then(m => m.SettingsComponent), title: 'Company settings · Cristore Services Management' },
  { path: '**', redirectTo: '' }
];
