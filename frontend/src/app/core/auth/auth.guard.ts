import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

export const authGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  return auth.ensureSession().then(() =>
    auth.isAuthenticated() ? true : router.createUrlTree(['/login']),
  );
};

export const guestGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  return auth.ensureSession().then(() =>
    auth.isAuthenticated() ? router.createUrlTree(['/stations/blocked']) : true,
  );
};

export const adminGuard: CanActivateFn = () => {
  const auth = inject(AuthService);
  const router = inject(Router);

  return auth.ensureSession().then(() =>
    auth.isAdmin() ? true : router.createUrlTree(['/stations/blocked']),
  );
};
