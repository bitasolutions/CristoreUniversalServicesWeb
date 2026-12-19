import { Routes } from '@angular/router';
import { permissionGuard, sessionGuard } from './core/session.guard';

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [sessionGuard], loadComponent: () => import('./features/home/home.component').then(m => m.HomeComponent), title: 'Home · Cristore Services Management' },
  { path: 'estates', canActivate: [sessionGuard, permissionGuard('estates.read')], loadComponent: () => import('./features/estates/estates.component').then(m => m.EstatesComponent), title: 'Estates · Cristore Services Management' },
  { path: 'customers', canActivate: [sessionGuard, permissionGuard('customers.read')], loadComponent: () => import('./features/customers/customers.component').then(m => m.CustomersComponent), title: 'Customers · Cristore Services Management' },
  { path: 'opening-balances', canActivate: [sessionGuard, permissionGuard('opening-balances.read')], loadComponent: () => import('./features/opening-balances/opening-balances.component').then(m => m.OpeningBalancesComponent), title: 'Opening balances · Cristore Services Management' },
  { path: 'settings', canActivate: [sessionGuard, permissionGuard('settings.read')], loadComponent: () => import('./features/settings/settings.component').then(m => m.SettingsComponent), title: 'Company settings · Cristore Services Management' },
  { path: '**', redirectTo: '' }
];
