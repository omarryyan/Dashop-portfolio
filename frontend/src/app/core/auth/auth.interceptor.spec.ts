import { HttpClient, HttpContext, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { API_BASE_URL } from '@core/config';
import { LiveNotificationService } from '../notifications/live-notification.service';
import { authInterceptor, isApiRequest } from './auth.interceptor';
import { CurrentUser } from './auth.models';
import { AuthService, SESSION_GENERATION } from './auth.service';

const stationsUrl = `${API_BASE_URL}/api/stations`;
const meUrl = `${API_BASE_URL}/api/auth/me`;

function stopLive(): ReturnType<typeof vi.spyOn> {
  const live = TestBed.inject(LiveNotificationService);
  return vi.spyOn(live, 'stop');
}

function finishLogin(http: HttpTestingController, accountUser: CurrentUser, csrf = 'csrf-1'): void {
  http.expectOne(`${API_BASE_URL}/api/auth/login`).flush(accountUser);
  http.expectOne(meUrl).flush(accountUser, { headers: { 'X-CSRF-TOKEN': csrf } });
}

function account(): CurrentUser {
  return {
    id: 'u-test',
    username: 'tuser',
    email: 'test@example.com',
    displayName: 'Test User',
    roles: ['Admin'],
    canReleaseStations: true,
  };
}

function setup(): {
  client: HttpClient;
  http: HttpTestingController;
  auth: AuthService;
  router: Router;
} {
  TestBed.configureTestingModule({
    providers: [
      provideRouter([]),
      provideHttpClient(withInterceptors([authInterceptor])),
      provideHttpClientTesting(),
    ],
  });

  return {
    client: TestBed.inject(HttpClient),
    http: TestBed.inject(HttpTestingController),
    auth: TestBed.inject(AuthService),
    router: TestBed.inject(Router),
  };
}

describe('isApiRequest', () => {
  it('matches the development API origin and ignores other URLs', () => {
    expect(isApiRequest(`${API_BASE_URL}/api/stations`, API_BASE_URL)).toBe(true);
    expect(isApiRequest(`${API_BASE_URL}/api/stations?status=blocked`, API_BASE_URL)).toBe(true);
    expect(isApiRequest('/api/stations', API_BASE_URL)).toBe(false);
    expect(isApiRequest('https://example.test/other', API_BASE_URL)).toBe(false);
  });

  it('matches relative /api paths for the Docker build and ignores unrelated URLs', () => {
    expect(isApiRequest('/api/auth/login', '')).toBe(true);
    expect(isApiRequest('/api/notifications', '')).toBe(true);
    expect(isApiRequest('/api/stations?status=released', '')).toBe(true);
    expect(isApiRequest('/api', '')).toBe(true);
    expect(isApiRequest('/apiary', '')).toBe(false);
    expect(isApiRequest('/assets/hero.png', '')).toBe(false);
    expect(isApiRequest('/admin/notifications', '')).toBe(false);
    expect(isApiRequest('https://example.test/api/stations', '')).toBe(false);
    expect(isApiRequest(`${API_BASE_URL}/api/stations`, '')).toBe(false);
  });
});

describe('authInterceptor', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  afterEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  it('sends credentials and the CSRF header on API writes without a bearer token', () => {
    const { client, http, auth } = setup();
    auth.login('admin@gmail.com', 'Admin123@').subscribe();
    finishLogin(http, account());

    client.post(stationsUrl, { ids: ['s-001'] }).subscribe();

    const req = http.expectOne(stationsUrl);
    expect(req.request.withCredentials).toBe(true);
    expect(req.request.headers.get('X-CSRF-TOKEN')).toBe('csrf-1');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({});
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    http.verify();
  });

  it('sends credentials on API reads and skips them for other origins', () => {
    const { client, http } = setup();

    client.get(stationsUrl).subscribe();
    client.get('https://example.test/other').subscribe();

    const api = http.expectOne(stationsUrl);
    expect(api.request.withCredentials).toBe(true);
    expect(api.request.headers.has('Authorization')).toBe(false);
    expect(api.request.headers.has('X-CSRF-TOKEN')).toBe(false);
    api.flush([]);

    const other = http.expectOne('https://example.test/other');
    expect(other.request.withCredentials).toBe(false);
    other.flush({});
    http.verify();
  });

  it('logs out and redirects to /login on 401 from a protected endpoint', () => {
    const { client, http, auth, router } = setup();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const stop = stopLive();
    auth.login('admin@gmail.com', 'Admin123@').subscribe();
    finishLogin(http, account());

    let failed = false;
    client.get(stationsUrl).subscribe({ error: () => (failed = true) });
    http.expectOne(stationsUrl).flush({ message: 'Authentication required.' }, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(true);
    expect(auth.isAuthenticated()).toBe(false);
    expect(navSpy).toHaveBeenCalledWith('/login');
    expect(stop).toHaveBeenCalled();
    http.verify();
  });

  it('logs out and stops notifications when the session check returns 401', () => {
    const { client, http, auth, router } = setup();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const stop = stopLive();
    auth.login('admin@gmail.com', 'Admin123@').subscribe();
    finishLogin(http, account());

    client.get(meUrl).subscribe({ error: () => {} });
    http.expectOne(meUrl).flush(
      { message: 'Authentication required.' },
      { status: 401, statusText: 'Unauthorized' },
    );

    expect(auth.isAuthenticated()).toBe(false);
    expect(navSpy).toHaveBeenCalledWith('/login');
    expect(stop).toHaveBeenCalled();
    http.verify();
  });

  it('keeps the session when the current-user endpoint is unavailable', () => {
    const { client, http, auth, router } = setup();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const stop = stopLive();
    auth.login('admin@gmail.com', 'Admin123@').subscribe();
    finishLogin(http, account());

    client.get(meUrl).subscribe({ error: () => {} });
    http.expectOne(meUrl).flush(
      { message: 'Database is unavailable.' },
      { status: 503, statusText: 'Service Unavailable' },
    );

    expect(auth.isAuthenticated()).toBe(true);
    expect(navSpy).not.toHaveBeenCalled();
    expect(stop).not.toHaveBeenCalled();
    http.verify();
  });

  it('ignores a 401 from an older session check after a newer login', () => {
    const { client, http, auth, router } = setup();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    auth.login('admin@gmail.com', 'Admin123@').subscribe();
    finishLogin(http, account());
    const stale = auth.currentSessionGeneration() - 1;

    client
      .get(meUrl, { context: new HttpContext().set(SESSION_GENERATION, stale) })
      .subscribe({ error: () => {} });
    http.expectOne(meUrl).flush(
      { message: 'Authentication required.' },
      { status: 401, statusText: 'Unauthorized' },
    );

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.user()?.id).toBe('u-test');
    expect(navSpy).not.toHaveBeenCalled();
    http.verify();
  });

  it('does not treat 403 as an expired session', () => {
    const { client, http, auth, router } = setup();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    const viewer = { ...account(), roles: ['Viewer'], canReleaseStations: false };
    auth.login('viewer@gmail.com', 'Viewer123@').subscribe();
    finishLogin(http, viewer);

    let failed = false;
    client.get(`${API_BASE_URL}/api/users`).subscribe({ error: () => (failed = true) });
    http
      .expectOne(`${API_BASE_URL}/api/users`)
      .flush({ message: 'You do not have permission to perform this action.' }, { status: 403, statusText: 'Forbidden' });

    expect(failed).toBe(true);
    expect(auth.isAuthenticated()).toBe(true);
    expect(navSpy).not.toHaveBeenCalled();
    http.verify();
  });

  it('does not redirect on 401 from the login endpoint', () => {
    const { client, http, auth, router } = setup();
    const navSpy = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    auth.login('admin@gmail.com', 'Admin123@').subscribe();
    finishLogin(http, account());

    client.post(`${API_BASE_URL}/api/auth/login`, {}).subscribe({ error: () => {} });
    http
      .expectOne(`${API_BASE_URL}/api/auth/login`)
      .flush({ message: 'Invalid' }, { status: 401, statusText: 'Unauthorized' });

    expect(auth.isAuthenticated()).toBe(true);
    expect(navSpy).not.toHaveBeenCalled();
    http.verify();
  });
});
