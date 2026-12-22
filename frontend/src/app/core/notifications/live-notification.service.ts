import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import {
  HttpTransportType,
  HubConnection,
  HubConnectionBuilder,
  IRetryPolicy,
} from '@microsoft/signalr';
import { firstValueFrom } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { AuthService } from '../auth/auth.service';
import { CsrfSignalRHttpClient } from './csrf-signalr-http-client';
import { NotificationMessage } from './notification.model';

export interface LiveToast {
  id: string;
  title: string;
  body: string;
  severity: string;
}

const RETRY_DELAYS_MS = [1000, 2000, 5000, 10000];

/**
 * One WebSocket for the Stations screen. The browser opens that socket directly.
 * A failed socket often hides the HTTP status, so a rejected session is confirmed
 * with GET /api/hubs/notifications before another attempt is scheduled.
 */
@Injectable({ providedIn: 'root' })
export class LiveNotificationService {
  private readonly auth = inject(AuthService);
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);

  private readonly toastSignal = signal<LiveToast[]>([]);
  private readonly timers = new Map<string, ReturnType<typeof setTimeout>>();
  private readonly seen = new Set<string>();

  private connection: HubConnection | null = null;
  private generation = 0;
  private active = false;
  private retryAttempt = 0;
  private csrfRefreshUsed = false;
  private endingSession = false;
  private retryTimer: ReturnType<typeof setTimeout> | null = null;

  readonly toasts = this.toastSignal.asReadonly();

  /** Starts the hub while the Stations shell is on screen. A second call does nothing. */
  start(): void {
    if (this.active) {
      return;
    }

    this.active = true;
    this.endingSession = false;
    this.retryAttempt = 0;
    this.csrfRefreshUsed = false;
    void this.open(this.generation);
  }

  /** Closes the socket, drops pending retries, and clears toasts. Safe to call twice. */
  stop(): void {
    this.generation += 1;
    this.active = false;
    this.clearRetry();
    this.clearToasts();
    const connection = this.connection;
    this.connection = null;
    if (connection) {
      void connection.stop().catch(() => undefined);
    }
  }

  dismiss(id: string): void {
    this.clearTimer(id);
    this.toastSignal.update((current) => current.filter((toast) => toast.id !== id));
  }

  private async open(generation: number): Promise<void> {
    if (!this.isCurrent(generation)) {
      return;
    }

    this.clearRetry();
    if (!this.auth.csrfToken()) {
      const refreshed = await this.auth.refreshCsrf();
      if (!this.isCurrent(generation)) {
        return;
      }
      if (!refreshed) {
        await this.endSession();
        return;
      }
    }

    const connection = this.createConnection(generation);
    this.connection = connection;
    connection.on('notification', (message: NotificationMessage) => {
      if (!this.isCurrent(generation)) {
        return;
      }
      this.addToast(message);
    });

    try {
      await connection.start();
    } catch (error: unknown) {
      if (this.connection === connection) {
        this.connection = null;
      }
      void connection.stop().catch(() => undefined);
      if (!this.isCurrent(generation)) {
        return;
      }
      await this.onStartFailed(generation, error);
      return;
    }

    if (!this.isCurrent(generation) || this.connection !== connection) {
      void connection.stop().catch(() => undefined);
      return;
    }

    this.retryAttempt = 0;
    this.csrfRefreshUsed = false;
    connection.onclose((error) => {
      if (!this.isCurrent(generation) || this.connection !== connection) {
        return;
      }
      this.connection = null;
      void this.afterDisconnect(generation, error);
    });
  }

  private createConnection(generation: number): HubConnection {
    const retry: IRetryPolicy = {
      nextRetryDelayInMilliseconds: (context) => {
        if (!this.isCurrent(generation)) {
          return null;
        }
        if (
          this.isUnauthorized(context.retryReason) ||
          this.isForbidden(context.retryReason) ||
          this.isCsrfRejected(context.retryReason)
        ) {
          return null;
        }
        // A browser WebSocket failure often has no HTTP status. Stop here so
        // onclose can ask the hub before any further attempt.
        if (this.statusCode(context.retryReason) === null) {
          return null;
        }
        return this.delayFor(context.previousRetryCount);
      },
    };

    return new HubConnectionBuilder()
      .withUrl(`${API_BASE_URL}/api/hubs/notifications`, {
        withCredentials: true,
        skipNegotiation: true,
        transport: HttpTransportType.WebSockets,
        httpClient: new CsrfSignalRHttpClient(this.auth),
      })
      .withAutomaticReconnect(retry)
      .build();
  }

  private async afterDisconnect(generation: number, error: unknown): Promise<void> {
    if (!this.isCurrent(generation)) {
      return;
    }
    if (this.isUnauthorized(error)) {
      await this.endSession();
      return;
    }
    if (this.isForbidden(error)) {
      this.stop();
      return;
    }
    if (error && this.isCsrfRejected(error)) {
      await this.onStartFailed(generation, error);
      return;
    }
    if (await this.hubRejectedSession(generation)) {
      return;
    }
    this.scheduleRetry(generation);
  }

  private async onStartFailed(generation: number, error: unknown): Promise<void> {
    if (!this.isCurrent(generation)) {
      return;
    }
    if (this.isUnauthorized(error)) {
      await this.endSession();
      return;
    }
    if (this.isForbidden(error)) {
      this.stop();
      return;
    }
    if (this.isCsrfRejected(error)) {
      if (this.csrfRefreshUsed) {
        this.stop();
        return;
      }
      this.csrfRefreshUsed = true;
      const refreshed = await this.auth.refreshCsrf();
      if (!this.isCurrent(generation)) {
        return;
      }
      if (!refreshed) {
        await this.endSession();
        return;
      }
      await this.open(generation);
      return;
    }
    if (this.statusCode(error) === null && (await this.hubRejectedSession(generation))) {
      return;
    }
    this.scheduleRetry(generation);
  }

  /**
   * GET the hub without upgrading. The hub applies the same ticket expiry as the
   * WebSocket, and this response still carries an HTTP status the browser can read.
   * 401 and 403 stop further attempts. A network failure does not.
   */
  private async hubRejectedSession(generation: number): Promise<boolean> {
    let status: number | null = null;
    try {
      await firstValueFrom(
        this.http.get(`${API_BASE_URL}/api/hubs/notifications`, {
          observe: 'response',
          responseType: 'text',
        }),
      );
    } catch (error: unknown) {
      status = error instanceof HttpErrorResponse ? error.status : 0;
    }

    if (!this.isCurrent(generation)) {
      return true;
    }
    if (status === 401) {
      await this.endSession();
      return true;
    }
    if (status === 403) {
      this.stop();
      return true;
    }
    return false;
  }

  private scheduleRetry(generation: number): void {
    if (!this.isCurrent(generation)) {
      return;
    }
    this.clearRetry();
    const delay = this.delayFor(this.retryAttempt);
    this.retryAttempt += 1;
    this.retryTimer = setTimeout(() => {
      this.retryTimer = null;
      void this.open(generation);
    }, delay);
  }

  private delayFor(attempt: number): number {
    return RETRY_DELAYS_MS[Math.min(Math.max(attempt, 0), RETRY_DELAYS_MS.length - 1)];
  }

  private async endSession(): Promise<void> {
    if (this.endingSession) {
      return;
    }
    this.endingSession = true;
    this.stop();
    this.auth.clearSession();
    await this.router.navigateByUrl('/login');
  }

  private addToast(message: NotificationMessage): void {
    if (!message?.id || this.seen.has(message.id)) {
      return;
    }
    this.seen.add(message.id);
    this.trimSeen();
    this.toastSignal.update((current) => [
      {
        id: message.id,
        title: message.title ?? '',
        body: message.body ?? '',
        severity: message.severity ?? 'Info',
      },
      ...current,
    ]);
    if (message.severity !== 'Critical') {
      const timer = setTimeout(() => this.dismiss(message.id), 5000);
      this.timers.set(message.id, timer);
    }
  }

  private trimSeen(): void {
    while (this.seen.size > 50) {
      const oldest = this.seen.values().next().value;
      if (!oldest || this.toastSignal().some((toast) => toast.id === oldest)) {
        break;
      }
      this.seen.delete(oldest);
    }
  }

  private clearToasts(): void {
    for (const timer of this.timers.values()) {
      clearTimeout(timer);
    }
    this.timers.clear();
    this.seen.clear();
    this.toastSignal.set([]);
  }

  private clearTimer(id: string): void {
    const timer = this.timers.get(id);
    if (timer !== undefined) {
      clearTimeout(timer);
      this.timers.delete(id);
    }
  }

  private clearRetry(): void {
    if (this.retryTimer !== null) {
      clearTimeout(this.retryTimer);
      this.retryTimer = null;
    }
  }

  private isCurrent(generation: number): boolean {
    return this.active && generation === this.generation;
  }

  private isUnauthorized(error: unknown): boolean {
    return this.statusCode(error) === 401;
  }

  private isForbidden(error: unknown): boolean {
    return this.statusCode(error) === 403;
  }

  private isCsrfRejected(error: unknown): boolean {
    return this.statusCode(error) === 400;
  }

  private statusCode(error: unknown): number | null {
    if (typeof error === 'object' && error !== null && 'statusCode' in error) {
      const code = (error as { statusCode?: unknown }).statusCode;
      if (typeof code === 'number') {
        return code;
      }
    }
    const message = error instanceof Error ? error.message : '';
    const match = /status code '(\d+)'/i.exec(message);
    return match ? Number(match[1]) : null;
  }
}
