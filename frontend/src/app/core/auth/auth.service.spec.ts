import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { API_BASE_URL } from '@core/config';
import { AuthService } from './auth.service';
import { CurrentUser } from './auth.models';

function user(roles: string[], canReleaseStations = roles.some((role) => role === 'Admin' || role === 'Operator')): CurrentUser {
  return {
    id: 'u-test',
    username: 'tuser',
    email: 'test@example.com',
    displayName: 'Test User',
    roles,
    canReleaseStations,
  };
}

function completeLogin(http: HttpTestingController, account: CurrentUser): void {
  http.expectOne(`${API_BASE_URL}/api/auth/login`).flush(account);
  http.expectOne(`${API_BASE_URL}/api/auth/me`).flush(account, {
    headers: { 'X-CSRF-TOKEN': 'csrf-auth' },
  });
}

const meUrl = `${API_BASE_URL}/api/auth/me`;

function createService(): { service: AuthService; http: HttpTestingController; router: Router } {
  TestBed.configureTestingModule({
    providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
  });

  return {
    service: TestBed.inject(AuthService),
    http: TestBed.inject(HttpTestingController),
    router: TestBed.inject(Router),
  };
}

function captureSessionTimer(): { tick: () => void; stopped: () => boolean } {
  let tick: (() => void) | null = null;
  vi.spyOn(globalThis, 'setInterval').mockImplementation((handler) => {
    tick = handler as () => void;
    return 1 as unknown as ReturnType<typeof setInterval>;
  });
  vi.spyOn(globalThis, 'clearInterval').mockImplementation(() => {
    tick = null;
  });
  return {
    tick: () => tick?.(),
    stopped: () => tick === null,
  };
}

describe('AuthService', () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  afterEach(() => {
    vi.restoreAllMocks();
    localStorage.clear();
    sessionStorage.clear();
  });

  it('starts logged out', () => {
    const { service } = createService();

    expect(service.isAuthenticated()).toBe(false);
    expect(service.displayName()).toBe('');
    expect(service.canReleaseStations()).toBe(false);
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('login stores the user from the response and does not keep a token', () => {
    const { service, http } = createService();
    const account = user(['Admin']);

    service.login('admin@gmail.com', 'Admin123@').subscribe();

    const req = http.expectOne(`${API_BASE_URL}/api/auth/login`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: 'admin@gmail.com', password: 'Admin123@' });
    req.flush(account);
    http.expectOne(`${API_BASE_URL}/api/auth/me`).flush(account, {
      headers: { 'X-CSRF-TOKEN': 'csrf-auth' },
    });

    expect(service.isAuthenticated()).toBe(true);
    expect(service.user()).toEqual(account);
    expect(service.displayName()).toBe('Test User');
    expect(service.role()).toBe('Admin');
    expect(service.isAdmin()).toBe(true);
    expect(service.canReleaseStations()).toBe(true);
    expect(service.csrfToken()).toBe('csrf-auth');
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    expect(JSON.stringify(service.user())).not.toContain('eyJ');
    http.verify();
  });

  it('isAdmin is false for non-admin roles', () => {
    const { service, http } = createService();
    service.login('viewer@gmail.com', 'Viewer123@').subscribe();
    completeLogin(http, user(['Viewer']));

    expect(service.isAuthenticated()).toBe(true);
    expect(service.role()).toBe('Viewer');
    expect(service.isAdmin()).toBe(false);
    expect(service.canReleaseStations()).toBe(false);
    http.verify();
  });

  it('canReleaseStations is true for Operator but isAdmin is false', () => {
    const { service, http } = createService();
    service.login('operator@gmail.com', 'Operator123@').subscribe();
    completeLogin(http, user(['Operator']));

    expect(service.canReleaseStations()).toBe(true);
    expect(service.isAdmin()).toBe(false);
    http.verify();
  });

  it('uses the permission flag from the server', () => {
    const { service, http } = createService();
    service.login('admin@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, user(['Admin'], false));

    expect(service.isAdmin()).toBe(true);
    expect(service.canReleaseStations()).toBe(false);
    http.verify();
  });

  it('uses the first role for display and checks all roles for isAdmin', () => {
    const { service, http } = createService();
    service.login('admin@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, user(['Operator', 'Admin']));

    expect(service.role()).toBe('Operator');
    expect(service.roles()).toEqual(['Operator', 'Admin']);
    expect(service.isAdmin()).toBe(true);
    expect(service.canReleaseStations()).toBe(true);
    http.verify();
  });

  it('logout calls the API and clears the session', () => {
    const { service, http } = createService();
    service.login('admin@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, user(['Admin']));

    let finished = false;
    service.logout().subscribe(() => (finished = true));

    const req = http.expectOne(`${API_BASE_URL}/api/auth/logout`);
    expect(req.request.method).toBe('POST');
    expect(service.isAuthenticated()).toBe(true);
    req.flush(null);
    expect(service.isAuthenticated()).toBe(false);
    http
      .expectOne(`${API_BASE_URL}/api/auth/me`)
      .flush(
        { message: 'Authentication required.' },
        { status: 401, statusText: 'Unauthorized', headers: { 'X-CSRF-TOKEN': 'csrf-anon' } },
      );
    expect(finished).toBe(true);
    expect(service.csrfToken()).toBe('csrf-anon');
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    http.verify();
  });

  it('restores the session from the current-user endpoint', async () => {
    const { service, http } = createService();
    const pending = service.ensureSession();

    const req = http.expectOne(`${API_BASE_URL}/api/auth/me`);
    expect(req.request.method).toBe('GET');
    req.flush(user(['Admin']), { headers: { 'X-CSRF-TOKEN': 'csrf-from-me' } });
    await pending;

    expect(service.isAuthenticated()).toBe(true);
    expect(service.displayName()).toBe('Test User');
    expect(service.csrfToken()).toBe('csrf-from-me');
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
    http.verify();
  });

  it('treats an unauthorized current-user response as logged out and keeps the CSRF token', async () => {
    const { service, http } = createService();
    const pending = service.ensureSession();

    http
      .expectOne(`${API_BASE_URL}/api/auth/me`)
      .flush(
        { message: 'Authentication required.' },
        { status: 401, statusText: 'Unauthorized', headers: { 'X-CSRF-TOKEN': 'csrf-anon' } },
      );
    await pending;

    expect(service.isAuthenticated()).toBe(false);
    expect(service.csrfToken()).toBe('csrf-anon');
    http.verify();
  });

  it('refreshes the CSRF token from the current-user endpoint', async () => {
    const { service, http } = createService();
    const pending = service.refreshCsrf();

    http.expectOne(`${API_BASE_URL}/api/auth/me`).flush(user(['Operator']), {
      headers: { 'X-CSRF-TOKEN': 'csrf-refreshed' },
    });

    await expect(pending).resolves.toBe(true);
    expect(service.csrfToken()).toBe('csrf-refreshed');
    expect(service.isAuthenticated()).toBe(true);
    http.verify();
  });

  it('shares one session request between callers', async () => {
    const { service, http } = createService();
    const first = service.ensureSession();
    const second = service.ensureSession();

    http.expectOne(`${API_BASE_URL}/api/auth/me`).flush(user(['Viewer']));
    await Promise.all([first, second]);

    expect(service.role()).toBe('Viewer');
    http.verify();
  });

  it('keeps the signed-in user when the follow-up session read cannot reach the database', () => {
    const { service, http } = createService();
    const account = user(['Admin']);
    service.login('admin@gmail.com', 'Admin123@').subscribe();
    http.expectOne(`${API_BASE_URL}/api/auth/login`).flush(account);
    http.expectOne(meUrl).flush(
      { message: 'Database is unavailable.' },
      { status: 503, statusText: 'Service Unavailable' },
    );

    expect(service.isAuthenticated()).toBe(true);
    expect(service.user()).toEqual(account);
    http.verify();
  });

  it('polls the session without overlapping and applies the current permissions', () => {
    const timer = captureSessionTimer();
    const { service, http, router } = createService();
    const nav = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    vi.spyOn(router, 'url', 'get').mockReturnValue('/admin/users');
    const account = user(['Admin']);
    service.login('admin@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, account);

    timer.tick();
    const first = http.expectOne(meUrl);
    timer.tick();
    expect(http.match(meUrl)).toEqual([]);

    const viewer = { ...account, roles: ['Viewer'], canReleaseStations: false, displayName: 'Ada Test' };
    first.flush(viewer);
    expect(service.isAdmin()).toBe(false);
    expect(service.canReleaseStations()).toBe(false);
    expect(service.displayName()).toBe('Ada Test');
    expect(service.isAuthenticated()).toBe(true);
    expect(nav).toHaveBeenCalledWith('/stations/blocked');

    timer.tick();
    http.expectOne(meUrl).flush(
      { message: 'Database is unavailable.' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    expect(service.isAuthenticated()).toBe(true);
    expect(service.role()).toBe('Viewer');

    timer.tick();
    http.expectOne(meUrl).error(new ProgressEvent('error'));
    expect(service.isAuthenticated()).toBe(true);

    timer.tick();
    http.expectOne(meUrl).flush(
      { message: 'Authentication required.' },
      { status: 401, statusText: 'Unauthorized' },
    );
    expect(service.isAuthenticated()).toBe(false);
    expect(timer.stopped()).toBe(true);
    vi.restoreAllMocks();
    http.verify();
  });

  it('does not let a late session response restore or replace the current login', () => {
    const timer = captureSessionTimer();
    const { service, http } = createService();
    const account = user(['Admin']);
    service.login('admin@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, account);

    timer.tick();
    const stale = http.expectOne(meUrl);
    service.logout().subscribe();
    http.expectOne(`${API_BASE_URL}/api/auth/logout`).flush(null);
    http.expectOne(meUrl).flush(
      { message: 'Authentication required.' },
      { status: 401, statusText: 'Unauthorized' },
    );
    stale.flush({ ...account, displayName: 'Stale' });
    expect(service.isAuthenticated()).toBe(false);

    const next = { ...account, id: 'u-next', displayName: 'Next User' };
    service.login('next@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, next);
    timer.tick();
    const late = http.expectOne(meUrl);
    service.clearSession();
    service.login('next@gmail.com', 'Admin123@').subscribe();
    completeLogin(http, next);
    late.flush(
      { message: 'Authentication required.' },
      { status: 401, statusText: 'Unauthorized' },
    );

    expect(service.user()?.id).toBe('u-next');
    expect(service.displayName()).toBe('Next User');
    vi.restoreAllMocks();
    http.verify();
  });
});
