import { HttpClient, HttpContext, HttpContextToken, HttpErrorResponse, HttpHeaders } from '@angular/common/http';
import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, firstValueFrom, map, of, switchMap, tap } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { CSRF_HEADER, CurrentUser, LoginRequest } from './auth.models';

/** How often a signed-in browser asks whether the account still exists. */
export const SESSION_CHECK_MS = 10_000;

/** Marks a session poll so a late 401 cannot sign out a newer login. -1 means any other request. */
export const SESSION_GENERATION = new HttpContextToken<number>(() => -1);

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly userSignal = signal<CurrentUser | null>(null);
  private readonly csrfSignal = signal<string | null>(null);
  private sessionPromise: Promise<void> | null = null;
  private sessionGeneration = 0;
  private sessionCheckTimer: ReturnType<typeof setInterval> | null = null;
  private sessionCheckInFlight = false;

  readonly user = this.userSignal.asReadonly();
  readonly isAuthenticated = computed(() => this.userSignal() !== null);
  readonly displayName = computed(() => this.userSignal()?.displayName ?? '');
  readonly role = computed(() => this.userSignal()?.roles[0] ?? '');
  readonly roles = computed(() => this.userSignal()?.roles ?? []);
  readonly isAdmin = computed(() => this.roles().includes('Admin'));
  /** Releasing stations requires Admin or Operator; Viewer accounts are read-only. */
  readonly canReleaseStations = computed(() => this.userSignal()?.canReleaseStations === true);

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopSessionCheck());
  }

  csrfToken(): string | null {
    return this.csrfSignal();
  }

  /** Generation captured when a session poll started. */
  currentSessionGeneration(): number {
    return this.sessionGeneration;
  }

  /** Loads the session once. Route guards and application startup share this call. */
  ensureSession(): Promise<void> {
    this.sessionPromise ??= this.loadSession();
    return this.sessionPromise;
  }

  login(email: string, password: string): Observable<CurrentUser> {
    const body: LoginRequest = { email, password };
    return this.http.post<CurrentUser>(`${API_BASE_URL}/api/auth/login`, body).pipe(
      tap((user) => this.setUser(user)),
      switchMap((user) => this.readSession(user).pipe(map((session) => session ?? user))),
    );
  }

  logout(): Observable<void> {
    return this.http.post<void>(`${API_BASE_URL}/api/auth/logout`, null).pipe(
      catchError(() => of(undefined)),
      tap(() => this.setUser(null)),
      switchMap(() => this.readSession(null).pipe(map(() => undefined))),
    );
  }

  clearSession(): void {
    this.setUser(null);
  }

  /** GET /api/auth/me again so a hub negotiate can send a current CSRF token. */
  refreshCsrf(): Promise<boolean> {
    return firstValueFrom(this.readSession(this.userSignal()).pipe(map((user) => user !== null)));
  }

  rememberCsrf(headers: HttpHeaders): void {
    const token = headers.get(CSRF_HEADER);
    if (token) {
      this.csrfSignal.set(token);
    }
  }

  private async loadSession(): Promise<void> {
    await firstValueFrom(this.readSession(null));
  }

  /** GET /api/auth/me. The CSRF token matches whoever the auth cookie identifies. */
  private readSession(fallback: CurrentUser | null): Observable<CurrentUser | null> {
    return this.http.get<CurrentUser>(`${API_BASE_URL}/api/auth/me`, { observe: 'response' }).pipe(
      tap((response) => {
        this.rememberCsrf(response.headers);
        const next = response.body ?? fallback;
        if (next) {
          this.applySessionUser(next);
        } else {
          this.setUser(null);
        }
      }),
      map((response) => response.body ?? fallback ?? this.userSignal()),
      catchError((err: unknown) => {
        if (err instanceof HttpErrorResponse) {
          this.rememberCsrf(err.headers);
          if (err.status === 401) {
            this.setUser(null);
          }
        }
        return of(this.userSignal());
      }),
    );
  }

  private setUser(user: CurrentUser | null): void {
    if (user === null) {
      if (this.userSignal() !== null) {
        this.sessionGeneration += 1;
      }
      this.userSignal.set(null);
      this.stopSessionCheck();
      return;
    }

    if (this.userSignal()?.id !== user.id) {
      this.sessionGeneration += 1;
    }
    this.userSignal.set(user);
    this.startSessionCheck();
  }

  private applySessionUser(user: CurrentUser): void {
    this.setUser(user);
    const path = this.router.url.split('?')[0];
    if (!user.roles.includes('Admin') && (path === '/admin' || path.startsWith('/admin/'))) {
      void this.router.navigateByUrl('/stations/blocked');
    }
  }

  private startSessionCheck(): void {
    if (this.sessionCheckTimer !== null) {
      return;
    }

    this.sessionCheckTimer = setInterval(() => this.checkSession(), SESSION_CHECK_MS);
  }

  private stopSessionCheck(): void {
    if (this.sessionCheckTimer !== null) {
      clearInterval(this.sessionCheckTimer);
      this.sessionCheckTimer = null;
    }
  }

  private checkSession(): void {
    if (this.sessionCheckInFlight || this.userSignal() === null) {
      return;
    }

    this.sessionCheckInFlight = true;
    const generation = this.sessionGeneration;
    this.http
      .get<CurrentUser>(`${API_BASE_URL}/api/auth/me`, {
        observe: 'response',
        context: new HttpContext().set(SESSION_GENERATION, generation),
      })
      .subscribe({
        next: (response) => {
          this.sessionCheckInFlight = false;
          this.rememberCsrf(response.headers);
          if (generation !== this.sessionGeneration || this.userSignal() === null || !response.body) {
            return;
          }
          this.applySessionUser(response.body);
        },
        error: (err: unknown) => {
          this.sessionCheckInFlight = false;
          if (generation !== this.sessionGeneration) {
            return;
          }
          if (err instanceof HttpErrorResponse) {
            this.rememberCsrf(err.headers);
            if (err.status === 401) {
              this.setUser(null);
            }
          }
        },
      });
  }
}
