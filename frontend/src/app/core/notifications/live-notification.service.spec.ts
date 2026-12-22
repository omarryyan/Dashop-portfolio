import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { throwError } from 'rxjs';
import { vi } from 'vitest';
import { AuthService } from '@core/auth';
import { LiveNotificationService } from './live-notification.service';

const harness = vi.hoisted(() => {
  const items: Array<{
    stopped: boolean;
    startCalls: number;
    closeHandler: ((error?: Error) => void) | null;
    rejectStart: ((error: Error) => void) | null;
    start: () => Promise<void>;
    stop: () => Promise<void>;
    on: (method: string, handler: (payload: unknown) => void) => void;
    onclose: (handler: (error?: Error) => void) => void;
    emit: (payload: unknown) => void;
  }> = [];
  const state = {
    failTimes: 0,
    websocketFailures: 0,
    mode: 'ok' as 'ok' | 'unauthorized' | 'csrf',
    hold: false,
    urlCall: null as { url: string; options?: { skipNegotiation?: boolean; transport?: number } } | null,
  };

  class HubConnectionBuilder {
    withUrl(url: string, options?: { skipNegotiation?: boolean; transport?: number }): this {
      state.urlCall = { url, options };
      return this;
    }

    withAutomaticReconnect(): this {
      return this;
    }

    build(): (typeof items)[number] {
      const connection = {
        stopped: false,
        startCalls: 0,
        closeHandler: null as ((error?: Error) => void) | null,
        handlers: new Map<string, (payload: unknown) => void>(),
        rejectStart: null as ((error: Error) => void) | null,
        start(): Promise<void> {
          this.startCalls += 1;
          if (state.hold) {
            return new Promise<void>((_, reject) => {
              this.rejectStart = reject;
            });
          }
          if (state.mode === 'unauthorized') {
            return Promise.reject(new Error("Failed to complete negotiation with the server: Status code '401'"));
          }
          if (state.mode === 'csrf') {
            return Promise.reject(new Error("Invalid CSRF token.: Status code '400'"));
          }
          if (state.websocketFailures > 0) {
            state.websocketFailures -= 1;
            return Promise.reject(new Error('WebSocket failed to connect'));
          }
          if (state.failTimes > 0) {
            state.failTimes -= 1;
            return Promise.reject(new Error('Failed to fetch'));
          }
          return Promise.resolve();
        },
        stop(): Promise<void> {
          this.stopped = true;
          this.rejectStart?.(new Error('stopped'));
          this.rejectStart = null;
          return Promise.resolve();
        },
        on(method: string, handler: (payload: unknown) => void): void {
          this.handlers.set(method, handler);
        },
        onclose(handler: (error?: Error) => void): void {
          this.closeHandler = handler;
        },
        emit(payload: unknown): void {
          this.handlers.get('notification')?.(payload);
        },
      };
      items.push(connection);
      return connection;
    }
  }

  return { items, state, HubConnectionBuilder };
});

vi.mock('@microsoft/signalr', () => ({
  HubConnectionBuilder: harness.HubConnectionBuilder,
  HttpTransportType: { WebSockets: 1 },
  DefaultHttpClient: class {},
  NullLogger: { instance: {} },
}));

function message(id: string, severity: string, body = 'Body') {
  return {
    id,
    title: `Title ${id}`,
    body,
    severity,
    createdAt: '2026-12-10T08:00:00Z',
    sentBy: 'admin',
  };
}

async function settle(): Promise<void> {
  for (let step = 0; step < 10; step += 1) {
    await Promise.resolve();
  }
}

describe('LiveNotificationService', () => {
  let service: LiveNotificationService;
  const auth = {
    csrfToken: vi.fn<() => string | null>(() => 'csrf-1'),
    refreshCsrf: vi.fn(async () => true),
    clearSession: vi.fn(),
  };
  const http = {
    get: vi.fn(),
  };
  const navigateByUrl = vi.fn(async () => true);

  function hubReachable(status = 404): void {
    http.get.mockReturnValue(
      throwError(() => new HttpErrorResponse({ status, statusText: 'Hub' })),
    );
  }

  beforeEach(() => {
    vi.useFakeTimers();
    harness.items.length = 0;
    harness.state.failTimes = 0;
    harness.state.websocketFailures = 0;
    harness.state.mode = 'ok';
    harness.state.hold = false;
    harness.state.urlCall = null;
    http.get.mockReset();
    hubReachable();
    auth.csrfToken.mockReset();
    auth.csrfToken.mockReturnValue('csrf-1');
    auth.refreshCsrf.mockReset();
    auth.refreshCsrf.mockResolvedValue(true);
    auth.clearSession.mockReset();
    navigateByUrl.mockClear();

    TestBed.configureTestingModule({
      providers: [
        { provide: AuthService, useValue: auth },
        { provide: HttpClient, useValue: http },
        { provide: Router, useValue: { navigateByUrl } },
      ],
    });
    service = TestBed.inject(LiveNotificationService);
  });

  afterEach(() => {
    service.stop();
    vi.useRealTimers();
    TestBed.resetTestingModule();
  });

  it('opens one WebSocket and skips negotiation', async () => {
    service.start();
    await settle();

    expect(harness.state.urlCall?.url).toContain('/api/hubs/notifications');
    expect(harness.state.urlCall?.options?.skipNegotiation).toBe(true);
    expect(harness.state.urlCall?.options?.transport).toBe(1);
    expect(http.get).not.toHaveBeenCalled();
  });

  it('opens one connection and ignores a second start', async () => {
    service.start();
    await settle();
    service.start();
    await settle();

    expect(harness.items).toHaveLength(1);
    expect(harness.items[0].stopped).toBe(false);
  });

  it('recovers from an initial connection failure', async () => {
    harness.state.failTimes = 1;
    service.start();
    await settle();

    expect(harness.items).toHaveLength(1);
    expect(harness.items[0].stopped).toBe(true);

    await vi.advanceTimersByTimeAsync(1000);
    await settle();

    expect(harness.items).toHaveLength(2);
    expect(harness.items[1].stopped).toBe(false);
  });

  it('drops an in-flight start on logout and does not retry', async () => {
    harness.state.hold = true;
    service.start();
    await settle();

    expect(harness.items).toHaveLength(1);
    service.stop();
    await settle();

    expect(harness.items[0].stopped).toBe(true);
    await vi.advanceTimersByTimeAsync(30_000);
    await settle();
    expect(harness.items).toHaveLength(1);
  });

  it('keeps a single live connection across rapid start and stop', async () => {
    service.start();
    service.stop();
    service.start();
    service.stop();
    service.start();
    await settle();

    expect(harness.items.filter((item) => !item.stopped)).toHaveLength(1);
  });

  it('stops retrying and clears the session when the hub error includes status 401', async () => {
    harness.state.mode = 'unauthorized';
    service.start();
    await settle();

    expect(auth.clearSession).toHaveBeenCalledOnce();
    expect(navigateByUrl).toHaveBeenCalledWith('/login');
    expect(http.get).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(30_000);
    await settle();
    expect(harness.items).toHaveLength(1);
  });

  it('stops retrying when a WebSocket failure hides the status and the hub rejects the session', async () => {
    harness.state.websocketFailures = 5;
    hubReachable(401);

    service.start();
    await settle();

    expect(http.get).toHaveBeenCalledOnce();
    expect(auth.clearSession).toHaveBeenCalledOnce();
    expect(navigateByUrl).toHaveBeenCalledWith('/login');
    await vi.advanceTimersByTimeAsync(30_000);
    await settle();
    expect(harness.items).toHaveLength(1);
    expect(http.get).toHaveBeenCalledOnce();
  });

  it('retries a status-less WebSocket failure while the hub still accepts the session', async () => {
    harness.state.websocketFailures = 1;
    hubReachable(404);

    service.start();
    await settle();

    expect(http.get).toHaveBeenCalledOnce();
    expect(auth.clearSession).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(1000);
    await settle();

    expect(harness.items).toHaveLength(2);
    expect(harness.items[1].stopped).toBe(false);
  });

  it('retries when the hub probe cannot reach the API', async () => {
    harness.state.websocketFailures = 1;
    hubReachable(0);

    service.start();
    await settle();

    expect(auth.clearSession).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(1000);
    await settle();
    expect(harness.items).toHaveLength(2);
  });

  it('refreshes a stale CSRF token once and then connects', async () => {
    harness.state.mode = 'csrf';
    auth.refreshCsrf.mockImplementation(async () => {
      harness.state.mode = 'ok';
      auth.csrfToken.mockReturnValue('csrf-2');
      return true;
    });

    service.start();
    await settle();

    expect(auth.refreshCsrf).toHaveBeenCalledOnce();
    expect(harness.items).toHaveLength(2);
    expect(harness.items[1].stopped).toBe(false);
  });

  it('does not keep retrying when the refreshed CSRF token is still rejected', async () => {
    harness.state.mode = 'csrf';
    service.start();
    await settle();

    expect(auth.refreshCsrf).toHaveBeenCalledOnce();
    expect(harness.items).toHaveLength(2);
    await vi.advanceTimersByTimeAsync(30_000);
    await settle();
    expect(harness.items).toHaveLength(2);
    expect(auth.clearSession).not.toHaveBeenCalled();
  });

  it('shows each severity, dismisses Info and Warning, and keeps Critical', async () => {
    service.start();
    await settle();
    const connection = harness.items[0];

    connection.emit(message('info', 'Info'));
    connection.emit(message('warn', 'Warning'));
    connection.emit(message('crit', 'Critical', 'Stay visible'));
    connection.emit(message('info', 'Info'));

    expect(service.toasts().map((toast) => toast.id)).toEqual(['crit', 'warn', 'info']);

    await vi.advanceTimersByTimeAsync(5000);
    expect(service.toasts().map((toast) => toast.id)).toEqual(['crit']);

    service.dismiss('crit');
    expect(service.toasts()).toEqual([]);
  });

  it('clears toasts when the connection stops', async () => {
    service.start();
    await settle();
    harness.items[0].emit(message('crit', 'Critical'));
    expect(service.toasts()).toHaveLength(1);

    service.stop();
    expect(service.toasts()).toEqual([]);
  });

  it('ends the session when an open connection is rejected as unauthorized', async () => {
    service.start();
    await settle();
    harness.items[0].closeHandler?.(new Error("Status code '401'"));
    await settle();

    expect(auth.clearSession).toHaveBeenCalledOnce();
    expect(navigateByUrl).toHaveBeenCalledWith('/login');
    expect(service.toasts()).toEqual([]);
    expect(http.get).not.toHaveBeenCalled();
  });

  it('does not keep reconnecting when a closed socket hides the status and the hub returns 401', async () => {
    service.start();
    await settle();
    hubReachable(401);

    harness.items[0].closeHandler?.(new Error('WebSocket closed'));
    await settle();

    expect(auth.clearSession).toHaveBeenCalledOnce();
    expect(service.toasts()).toEqual([]);
    await vi.advanceTimersByTimeAsync(30_000);
    await settle();
    expect(harness.items).toHaveLength(1);
  });

  it('reconnects after a closed socket when the hub still accepts the session', async () => {
    service.start();
    await settle();
    hubReachable(404);

    harness.items[0].closeHandler?.(new Error('WebSocket closed'));
    await settle();
    await vi.advanceTimersByTimeAsync(1000);
    await settle();

    expect(auth.clearSession).not.toHaveBeenCalled();
    expect(harness.items).toHaveLength(2);
    expect(harness.items[1].stopped).toBe(false);
  });
});
