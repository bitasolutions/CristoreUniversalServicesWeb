import { Routes } from '@angular/router';
import { sessionGuard } from './core/session.guard';

export const routes: Routes = [
  { path: '', pathMatch: 'full', canActivate: [sessionGuard], loadComponent: () => import('./features/home/home.component').then(m => m.HomeComponent), title: 'Home · Cristore Services Management' },
  { path: '**', redirectTo: '' }
];
