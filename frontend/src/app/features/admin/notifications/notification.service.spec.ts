import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@core/config';
import { NotificationService } from './notification.service';
import { CreateNotificationRequest, NotificationMessage } from './notifications.models';

const URL = `${API_BASE_URL}/api/notifications`;

const request: CreateNotificationRequest = {
  title: 'Disk almost full',
  body: 'Check the log disk.',
  severity: 'Warning',
};

const message: NotificationMessage = {
  id: '11111111-1111-1111-1111-111111111111',
  title: 'Disk almost full',
  body: 'Check the log disk.',
  severity: 'Warning',
  createdAt: '2026-12-09T12:00:00Z',
  sentBy: 'admin',
};

describe('NotificationService', () => {
  let service: NotificationService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(NotificationService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('send posts CreateNotificationRequest to /api/notifications', () => {
    let received: NotificationMessage | undefined;
    service.send(request).subscribe((value) => {
      received = value;
    });

    const req = http.expectOne(URL);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(request);
    req.flush(message);

    expect(received).toEqual(message);
  });

  it('list gets /api/notifications and keeps the response order', () => {
    const older: NotificationMessage = { ...message, id: 'older', title: 'Older' };
    let received: NotificationMessage[] | undefined;
    service.list().subscribe((value) => {
      received = value;
    });

    const req = http.expectOne(URL);
    expect(req.request.method).toBe('GET');
    req.flush([message, older]);

    expect(received).toEqual([message, older]);
  });

  it('leaves API error bodies for the caller to read', () => {
    let status = 0;
    let body: unknown;
    service.list().subscribe({
      error: (err: { status: number; error: unknown }) => {
        status = err.status;
        body = err.error;
      },
    });

    http
      .expectOne(URL)
      .flush(
        { message: 'Notifications are unavailable.' },
        { status: 503, statusText: 'Service Unavailable' },
      );

    expect(status).toBe(503);
    expect(body).toEqual({ message: 'Notifications are unavailable.' });
  });
});
