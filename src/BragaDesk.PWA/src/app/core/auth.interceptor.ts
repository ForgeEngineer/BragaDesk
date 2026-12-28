import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, from, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

/** The calls that work without an access token. Refreshing after a failed one of these would loop. */
const ANONYMOUS = /^\/api\/v1\/auth\/(login|register|registration|refresh|logout|invite\/open|invite\/accept|reset\/open|reset)$|^\/api\/v1\/demo\//;

/** Holds the refresh lock while it runs, so waiting for a refresh would never end. */
const NO_RETRY = /^\/api\/v1\/auth\/change-password$/;

const withToken = (request: HttpRequest<unknown>, token: string | null) =>
  token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

/** Adds the access token to API calls; on a 401, one silent refresh and one retry. */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/api/') || ANONYMOUS.test(request.url)) return next(request);

  const auth = inject(AuthService);
  const used = auth.token;
  return next(withToken(request, used)).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401 || NO_RETRY.test(request.url)) return throwError(() => error);
      return from(auth.renew(used)).pipe(
        switchMap((renewed) => (renewed ? next(withToken(request, auth.token)) : throwError(() => error))),
      );
    }),
  );
};
