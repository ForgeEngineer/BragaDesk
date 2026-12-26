import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { safeReturnUrl } from './url-filters';

/** Private pages. When the server can't be reached the page still opens; the app shows "try again" instead of it. */
export const signedInGuard: CanActivateFn = async (_, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.start();
  return auth.state() !== 'signedOut'
    || router.createUrlTree(['/sign-in'], { queryParams: state.url === '/' ? {} : { returnUrl: state.url } });
};

/** Sign-in and register: someone already signed in goes straight on. */
export const signedOutGuard: CanActivateFn = async (route) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  await auth.start();
  return auth.state() !== 'signedIn' || router.parseUrl(safeReturnUrl(route.queryParamMap.get('returnUrl')));
};

export const registrationOpenGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  try {
    return (await auth.registration()).isOpen || router.createUrlTree(['/sign-in']);
  } catch {
    return router.createUrlTree(['/sign-in']);
  }
};
