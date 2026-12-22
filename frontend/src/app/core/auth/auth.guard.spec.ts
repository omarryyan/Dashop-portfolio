import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import {
  ActivatedRouteSnapshot,
  CanActivateFn,
  provideRouter,
  Router,
  RouterStateSnapshot,
  UrlTree,
} from '@angular/router';
import { API_BASE_URL } from '@core/config';
import { adminGuard, authGuard, guestGuard } from './auth.guard';
import { authInterceptor } from './auth.interceptor';
import { CurrentUser } from './auth.models';
import { AuthService } from './auth.service';

function account(roles: string[]): CurrentUser {
  return {
    id: 'u-test',
    username: 'tuser',
    email: 'test@example.com',
    displayName: 'Test User',
    roles,
    canReleaseStations: roles.some((role) => role === 'Admin' || role === 'Operator'),
  };
}

function setup(): { router: Router; http: HttpTestingController } {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([authInterceptor])),
      provideHttpClientTesting(),
    ],
  });

  return {
    router: TestBed.inject(Router),
    http: TestBed.inject(HttpTestingController),
  };
}

function begin(guard: CanActivateFn): Promise<boolean | UrlTree> {
  return TestBed.runInInjectionContext(() =>
    guard({} as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
  ) as Promise<boolean | UrlTree>;
}

function settle(http: HttpTestingController, user: CurrentUser | null): void {
  const req = http.expectOne(`${API_BASE_URL}/api/auth/me`);
  expect(req.request.withCredentials).toBe(true);
  if (user) {
    req.flush(user, { headers: { 'X-CSRF-TOKEN': 'csrf' } });
  } else {
    req.flush(
      { message: 'Authentication required.' },
      { status: 401, statusText: 'Unauthorized', headers: { 'X-CSRF-TOKEN': 'csrf' } },
    );
  }
}

describe('auth guards', () => {
  afterEach(() => {
    localStorage.clear();
    sessionStorage.clear();
    TestBed.inject(HttpTestingController).verify();
  });

  describe('authGuard', () => {
    it('redirects to /login when logged out', async () => {
      const { router, http } = setup();
      const pending = begin(authGuard);
      settle(http, null);

      const result = await pending;

      expect(result).toBeInstanceOf(UrlTree);
      expect(router.serializeUrl(result as UrlTree)).toBe('/login');
    });

    it('allows a logged-in user', async () => {
      const { http } = setup();
      const pending = begin(authGuard);
      settle(http, account(['Admin']));

      expect(await pending).toBe(true);
    });

    it('waits for the session before redirecting', async () => {
      const { http } = setup();
      const pending = begin(authGuard);
      expect(TestBed.inject(AuthService).isAuthenticated()).toBe(false);

      settle(http, account(['Operator']));

      expect(await pending).toBe(true);
    });
  });

  describe('guestGuard', () => {
    it('allows a logged-out user', async () => {
      const { http } = setup();
      const pending = begin(guestGuard);
      settle(http, null);

      expect(await pending).toBe(true);
    });

    it('redirects a logged-in user to the stations page', async () => {
      const { router, http } = setup();
      const pending = begin(guestGuard);
      settle(http, account(['Admin']));

      const result = await pending;

      expect(router.serializeUrl(result as UrlTree)).toBe('/stations/blocked');
    });
  });

  describe('adminGuard', () => {
    it('allows an Admin', async () => {
      const { http } = setup();
      const pending = begin(adminGuard);
      settle(http, account(['Admin']));

      expect(await pending).toBe(true);
    });

    it('redirects a non-admin to the stations page', async () => {
      const { router, http } = setup();
      const pending = begin(adminGuard);
      settle(http, account(['Operator']));

      const result = await pending;

      expect(router.serializeUrl(result as UrlTree)).toBe('/stations/blocked');
    });

    it('redirects a Viewer to the stations page', async () => {
      const { router, http } = setup();
      const pending = begin(adminGuard);
      settle(http, account(['Viewer']));

      const result = await pending;

      expect(router.serializeUrl(result as UrlTree)).toBe('/stations/blocked');
    });

    it('redirects a logged-out user to the stations page', async () => {
      const { router, http } = setup();
      const pending = begin(adminGuard);
      settle(http, null);

      const result = await pending;

      expect(router.serializeUrl(result as UrlTree)).toBe('/stations/blocked');
    });
  });
});
