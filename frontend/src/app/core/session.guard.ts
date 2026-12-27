import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

// The shell restores the server session before mounting protected routes.
export const sessionGuard: CanActivateFn = () => inject(AuthService).session() !== null;

// Navigation convenience only: the API enforces every permission. Admin passes without grants.
export const permissionGuard = (permission: string): CanActivateFn => () =>
  inject(AuthService).can(permission) || inject(Router).createUrlTree(['/']);

// M23: admin-only screens (the API refuses everyone else with 403).
export const adminGuard: CanActivateFn = () => inject(AuthService).isAdmin() || inject(Router).createUrlTree(['/']);

// Platform › Companies: peter (superadmin) only; the API answers everyone else with 404.
export const superadminGuard: CanActivateFn = () => inject(AuthService).session()?.superadmin === true || inject(Router).createUrlTree(['/']);
