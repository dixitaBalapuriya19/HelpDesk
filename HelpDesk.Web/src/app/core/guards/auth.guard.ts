import { inject } from '@angular/core';
import { CanActivateFn, Router, UrlTree } from '@angular/router';
import { AuthService } from '../services/auth.service';

export const CHANGE_PASSWORD_ROUTE = '/account/password';

/**
 * A user with a temporary password can only reach the change-password screen.
 * Returns the redirect to use, or null when the user may continue.
 */
function forcedPasswordRedirect(authService: AuthService, router: Router, targetUrl?: string): UrlTree | null {
  if (!authService.mustChangePassword()) {
    return null;
  }
  if (targetUrl && targetUrl.startsWith(CHANGE_PASSWORD_ROUTE)) {
    return null;
  }
  return router.createUrlTree([CHANGE_PASSWORD_ROUTE]);
}

export const authGuard: CanActivateFn = (_route, state) => {
  const authService = inject(AuthService);
  const router = inject(Router);

  if (!authService.isAuthenticated()) {
    return router.createUrlTree(['/login']);
  }

  return forcedPasswordRedirect(authService, router, state.url) ?? true;
};

export const roleGuard = (allowedRoles: string[]): CanActivateFn => {
  return () => {
    const authService = inject(AuthService);
    const router = inject(Router);

    if (!authService.isAuthenticated()) {
      return router.createUrlTree(['/login']);
    }

    const forced = forcedPasswordRedirect(authService, router);
    if (forced) {
      return forced;
    }

    if (allowedRoles.some((role) => authService.hasRole(role))) {
      return true;
    }

    return router.createUrlTree([authService.getDashboardRoute()]);
  };
};

export const dashboardRedirectGuard: CanActivateFn = () => {
  const authService = inject(AuthService);
  const router = inject(Router);

  if (!authService.isAuthenticated()) {
    return router.createUrlTree(['/login']);
  }

  return forcedPasswordRedirect(authService, router) ?? router.createUrlTree([authService.getDashboardRoute()]);
};
