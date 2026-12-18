import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

// The shell restores the server session before mounting protected routes.
export const sessionGuard: CanActivateFn = () => inject(AuthService).session() !== null;

// Navigation convenience only: the API enforces every permission. Admin passes without grants.
export const permissionGuard = (permission: string): CanActivateFn => () =>
  inject(AuthService).can(permission) || inject(Router).createUrlTree(['/']);
