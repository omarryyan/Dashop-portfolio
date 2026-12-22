import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { vi } from 'vitest';
import { API_BASE_URL } from '@core/config';
import { adminGuard } from '@core/auth';
import { routes } from '../../../app.routes';
import { NotificationDialogComponent } from './notification-dialog.component';
import { NotificationMessage } from './notifications.models';
import { NotificationsPage } from './notifications.page';

const URL = `${API_BASE_URL}/api/notifications`;

function sample(overrides: Partial<NotificationMessage> = {}): NotificationMessage {
  return {
    id: 'same-id',
    title: 'Disk almost full',
    body: 'Check the log disk.',
    severity: 'Warning',
    createdAt: '2026-12-09T12:00:00Z',
    sentBy: 'admin',
    ...overrides,
  };
}

describe('NotificationsPage', () => {
  let fixture: ComponentFixture<NotificationsPage>;
  let page: NotificationsPage;
  let http: HttpTestingController;

  function text(): string {
    fixture.detectChanges();
    return fixture.nativeElement.textContent as string;
  }

  function listButton(): HTMLButtonElement {
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('.list-button');
  }

  async function openDialog(): Promise<NotificationDialogComponent> {
    fixture.nativeElement.querySelector('.notifications__actions .btn--primary').click();
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture.debugElement.query(By.directive(NotificationDialogComponent)).componentInstance;
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [NotificationsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(NotificationsPage);
    page = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => {
    vi.useRealTimers();
    if (fixture.nativeElement.isConnected) {
      fixture.destroy();
    }
    http.verify();
  });

  it('registers the page on the admin route guarded for Admin only', () => {
    const layout = routes.find((route) => route.path === '');
    const admin = layout?.children?.find((route) => route.path === 'admin');
    const child = admin?.children?.find((route) => route.path === 'notifications');

    expect(admin?.canActivate).toContain(adminGuard);
    expect(admin?.canActivateChild).toContain(adminGuard);
    expect(child?.component).toBe(NotificationsPage);
    expect(child?.data).toEqual({ title: 'System notifications' });
  });

  it('does not call the API on init and shows the retrieval prompt', () => {
    http.expectNone(URL);
    expect(listButton().textContent).toContain('Show notifications');
    expect(listButton().querySelector('svg')).toBeNull();
    expect(text()).toContain('+ Add notification');
    expect(text()).toContain('Click Show notifications to retrieve the latest notifications.');
    expect(text()).not.toContain('No notifications.');
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
    expect(fixture.nativeElement.querySelectorAll('th')).toHaveLength(5);
  });

  it('does not retrieve notifications while the add dialog is open', async () => {
    const dialog = await openDialog();
    dialog.form.controls.title.setValue('Disk');
    dialog.form.controls.body.setValue('Body');
    fixture.detectChanges();

    http.expectNone(URL);
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).not.toBeNull();
  });

  it('does not post an empty or whitespace-only form', async () => {
    const dialog = await openDialog();

    expect(dialog.form.invalid).toBe(true);
    dialog.send();
    http.expectNone(URL);

    dialog.form.setValue({ title: '   ', body: ' \n ', severity: 'Info' });
    fixture.detectChanges();
    dialog.send();

    http.expectNone(URL);
    expect(fixture.nativeElement.querySelector('.field__error')).toBeNull();
  });

  it('posts trimmed title, body, and severity once', async () => {
    const dialog = await openDialog();
    dialog.form.setValue({
      title: '  Disk almost full  ',
      body: '  Check the log disk.  ',
      severity: 'Warning',
    });

    dialog.send();

    const req = http.expectOne(URL);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({
      title: 'Disk almost full',
      body: 'Check the log disk.',
      severity: 'Warning',
    });
    req.flush(sample());
  });

  it('ignores a second send while the first request is pending', async () => {
    const dialog = await openDialog();
    dialog.form.setValue({ title: 'Title', body: 'Body', severity: 'Info' });

    dialog.send();
    dialog.send();

    const reqs = http.match(URL);
    expect(reqs).toHaveLength(1);
    expect(page.sending()).toBe(true);
    fixture.detectChanges();
    const modal = fixture.nativeElement.querySelector('[role="dialog"]');
    expect(modal.querySelector('input').disabled).toBe(true);
    expect(modal.querySelector('textarea').disabled).toBe(true);
    expect(modal.querySelector('select').disabled).toBe(true);
    expect(modal.querySelector('button[type="submit"]').disabled).toBe(true);
    expect(modal.querySelector('.btn--outline').disabled).toBe(true);

    reqs[0].flush(sample());
    fixture.detectChanges();

    expect(page.sending()).toBe(false);
    expect(page.dialogOpen()).toBe(false);
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).toBeNull();
    expect(text()).toContain('Notification sent.');
    expect(text()).toContain('Click Show notifications to retrieve the latest notifications.');
    expect(listButton().textContent).toContain('Show notifications');
    http.expectNone(URL);
  });

  it('clears the success message without loading the list', () => {
    vi.useFakeTimers();
    page.send({ title: 'Title', body: 'Body', severity: 'Info' });
    http.expectOne(URL).flush(sample());
    expect(page.sendSuccess()).toBe('Notification sent.');
    expect(page.rows()).toEqual([]);

    vi.advanceTimersByTime(4000);

    expect(page.sendSuccess()).toBe('');
    http.expectNone(URL);
  });

  it('keeps the modal and entered values when sending fails', async () => {
    const dialog = await openDialog();
    dialog.form.setValue({ title: 'Disk almost full', body: 'Check the log disk.', severity: 'Warning' });

    dialog.send();
    http.expectOne(URL).flush(
      { message: 'Notifications are unavailable.' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    fixture.detectChanges();

    expect(page.dialogOpen()).toBe(true);
    expect(dialog.form.disabled).toBe(false);
    expect(dialog.form.getRawValue()).toEqual({
      title: 'Disk almost full',
      body: 'Check the log disk.',
      severity: 'Warning',
    });
    expect(text()).toContain('Notifications are unavailable.');
    expect(text()).not.toContain('Notification sent.');
    http.expectNone(URL);
  });

  it('discards unsent input when Cancel closes the modal', async () => {
    const dialog = await openDialog();
    dialog.form.controls.title.setValue('Draft title');
    fixture.detectChanges();

    fixture.nativeElement.querySelector('[role="dialog"] .btn--outline').click();
    fixture.detectChanges();

    expect(page.dialogOpen()).toBe(false);
    http.expectNone(URL);

    const reopened = await openDialog();
    expect(reopened.form.getRawValue()).toEqual({ title: '', body: '', severity: 'Info' });
    expect(reopened.form.pristine).toBe(true);
    expect(reopened.form.untouched).toBe(true);
  });

  it('does not close the modal when the backdrop is clicked', async () => {
    await openDialog();

    fixture.nativeElement.querySelector('.overlay').click();
    fixture.detectChanges();

    expect(page.dialogOpen()).toBe(true);
    expect(fixture.nativeElement.querySelector('[role="dialog"]')).not.toBeNull();
  });

  it('renders returned rows in order, including a repeated id, and renames the button', () => {
    const newer = sample({ title: 'Newer title', body: 'Newest body', severity: 'Critical' });
    const older = sample({ title: 'Older title', body: 'Older body', severity: 'Info', sentBy: 'admin' });

    page.showNotifications();
    expect(text()).toContain('Loading notifications…');
    expect(listButton().textContent).toContain('Show notifications');
    expect(fixture.nativeElement.querySelectorAll('th')).toHaveLength(5);

    http.expectOne(URL).flush([newer, older]);
    fixture.detectChanges();

    const body = fixture.nativeElement.querySelector('tbody').textContent as string;
    expect(body.indexOf('Newer title')).toBeGreaterThanOrEqual(0);
    expect(body.indexOf('Older title')).toBeGreaterThan(body.indexOf('Newer title'));
    expect(body).toContain('Newest body');
    expect(body).toContain('Critical');
    expect(body).toContain('Info');
    expect(body).toContain('admin');
    expect(body).toContain(page.formatCreatedAt(newer.createdAt));
    expect(text()).not.toContain('No notifications.');
    expect(listButton().textContent).toContain('Refresh');
    expect(listButton().querySelector('svg')).not.toBeNull();
    expect(listButton().textContent).not.toContain('Show notifications');
  });

  it('shows No notifications only after a successful empty GET', () => {
    page.showNotifications();
    http.expectOne(URL).flush([]);
    fixture.detectChanges();

    expect(text()).toContain('No notifications.');
    expect(listButton().textContent).toContain('Refresh');
    expect(fixture.nativeElement.querySelectorAll('th')).toHaveLength(5);
  });

  it('shows a list error and keeps the prompt when the first GET fails', () => {
    page.showNotifications();
    http.expectOne(URL).flush(
      { message: 'Notifications are unavailable.' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    fixture.detectChanges();

    expect(text()).toContain('Notifications are unavailable.');
    expect(text()).toContain('Click Show notifications to retrieve the latest notifications.');
    expect(text()).not.toContain('No notifications.');
    expect(listButton().textContent).toContain('Show notifications');
    expect(fixture.nativeElement.querySelectorAll('th')).toHaveLength(5);
  });

  it('keeps previously loaded rows when a refresh fails', () => {
    page.showNotifications();
    http.expectOne(URL).flush([sample({ title: 'Still here' })]);
    fixture.detectChanges();

    page.showNotifications();
    http.expectOne(URL).flush(
      { message: 'Notifications are unavailable.' },
      { status: 503, statusText: 'Service Unavailable' },
    );
    fixture.detectChanges();

    expect(text()).toContain('Still here');
    expect(text()).toContain('Notifications are unavailable.');
    expect(text()).not.toContain('No notifications.');
    expect(listButton().textContent).toContain('Refresh');
  });

  it('ignores an older Show notifications response', () => {
    page.showNotifications();
    page.showNotifications();

    const reqs = http.match(URL);
    expect(reqs).toHaveLength(2);
    expect(reqs[0].cancelled).toBe(true);

    reqs[1].flush([sample({ title: 'Latest list' })]);
    fixture.detectChanges();

    expect(page.rows().map((row) => row.title)).toEqual(['Latest list']);
    expect(text()).toContain('Latest list');
  });

  it('does not replace the current rows after a successful send', () => {
    page.showNotifications();
    http.expectOne(URL).flush([sample({ title: 'Still here' })]);
    fixture.detectChanges();

    page.send({ title: 'Title', body: 'Body', severity: 'Info' });
    http.expectOne(URL).flush(sample({ title: 'Sent only' }));
    fixture.detectChanges();

    expect(page.rows().map((row) => row.title)).toEqual(['Still here']);
    expect(text()).toContain('Notification sent.');
    expect(text()).not.toContain('Sent only');
    http.expectNone(URL);
  });

  it('cancels a pending request when the page is destroyed', () => {
    page.send({ title: 'Title', body: 'Body', severity: 'Info' });
    page.showNotifications();

    const pending = http.match(URL);
    expect(pending).toHaveLength(2);

    fixture.destroy();

    expect(pending.every((req) => req.cancelled)).toBe(true);
  });
});
