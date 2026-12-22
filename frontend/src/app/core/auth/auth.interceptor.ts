import { HttpErrorResponse, HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, tap, throwError } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { LiveNotificationService } from '../notifications/live-notification.service';
import { CSRF_HEADER } from './auth.models';
import { AuthService, SESSION_GENERATION } from './auth.service';

/**
 * Development uses an absolute base (`http://localhost:5014`).
 * The Docker build sets that base to an empty string, so API calls are
 * same-origin paths such as `/api/auth/login`. An empty string matches every
 * URL, so the Docker case matches only `/api` and `/api/...`.
 */
export function isApiRequest(url: string, baseUrl: string): boolean {
  if (baseUrl.length === 0) {
    return url === '/api' || url.startsWith('/api/');
  }

  return url.startsWith(baseUrl);
}

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  const live = inject(LiveNotificationService);
  const isApi = isApiRequest(req.url, API_BASE_URL);

  let request = req;
  if (isApi) {
    const headers: Record<string, string> = {};
    const csrf = auth.csrfToken();
    const changesState = req.method !== 'GET' && req.method !== 'HEAD' && req.method !== 'OPTIONS';
    if (changesState && csrf) {
      headers[CSRF_HEADER] = csrf;
    }
    request = req.clone({ withCredentials: true, setHeaders: headers });
  }

  return next(request).pipe(
    tap((event) => {
      if (event instanceof HttpResponse) {
        auth.rememberCsrf(event.headers);
      }
    }),
    catchError((err: unknown) => {
      if (err instanceof HttpErrorResponse) {
        auth.rememberCsrf(err.headers);
        const generation = req.context.get(SESSION_GENERATION);
        const staleSessionCheck = generation !== -1 && generation !== auth.currentSessionGeneration();
        if (
          err.status === 401 &&
          isApi &&
          auth.isAuthenticated() &&
          !req.url.includes('/api/auth/login') &&
          !staleSessionCheck
        ) {
          live.stop();
          auth.clearSession();
          void router.navigateByUrl('/login');
        }
      }
      return throwError(() => err);
    }),
  );
};
