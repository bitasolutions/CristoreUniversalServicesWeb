import { inject } from '@angular/core';
import { CanActivateFn } from '@angular/router';
import { AuthService } from './auth.service';

// The shell restores the server session before mounting protected routes.
export const sessionGuard: CanActivateFn = () => inject(AuthService).session() !== null;
