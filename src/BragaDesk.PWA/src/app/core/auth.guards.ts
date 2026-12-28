import { inject } from '@angular/core';
import { CanActivateFn, CanMatchFn, Router } from '@angular/router';
import { AuthService } from './auth.service';
import { DemoService } from './demo.service';
import { safeReturnUrl } from './url-filters';

/** Private pages. When the server can't be reached the page still opens; the app shows "try again" instead of it. */
export const signedInGuard: CanActivateFn = async (_, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const demo = inject(DemoService);
  await auth.start();
  if (auth.state() === 'signedOut' && demo.wasOver()) return router.parseUrl('/demo-over');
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

/** The pages of the public demo. Anywhere else there are no such addresses. */
export const demoOnly: CanMatchFn = () => inject(DemoService).isOn;

/** "/" in the demo, for somebody signed out. For everybody else "/" is Today. */
export const demoFirstPage: CanMatchFn = async () => {
  const [demo, auth, router] = [inject(DemoService), inject(AuthService), inject(Router)];
  if (!demo.isOn) return false;
  await auth.start();
  return auth.state() === 'signedOut' && (demo.isOver() ? router.parseUrl('/demo-over') : true);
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
