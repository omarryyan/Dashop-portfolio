import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { LiveNotificationService, LiveToast } from '@core/notifications/live-notification.service';
import { NotificationToastComponent } from './notification-toast.component';

describe('NotificationToastComponent', () => {
  let fixture: ComponentFixture<NotificationToastComponent>;
  const toasts = signal<LiveToast[]>([]);
  const dismiss = vi.fn();

  beforeEach(async () => {
    dismiss.mockReset();
    toasts.set([
      { id: 'info', title: 'Info title', body: 'Info body', severity: 'Info' },
      { id: 'warn', title: 'Warning title', body: 'Warning body', severity: 'Warning' },
      { id: 'crit', title: 'Critical title', body: 'Critical body', severity: 'Critical' },
    ]);

    await TestBed.configureTestingModule({
      imports: [NotificationToastComponent],
      providers: [
        {
          provide: LiveNotificationService,
          useValue: { toasts: toasts.asReadonly(), dismiss },
        },
      ],
    }).compileComponents();

    fixture = TestBed.createComponent(NotificationToastComponent);
    fixture.detectChanges();
  });

  it('stacks Info, Warning, and Critical with a dismiss control', () => {
    const articles = fixture.nativeElement.querySelectorAll('article');
    expect(articles).toHaveLength(3);
    expect(articles[0].getAttribute('role')).toBe('status');
    expect(articles[1].getAttribute('role')).toBe('status');
    expect(articles[2].getAttribute('role')).toBe('alert');
    expect(articles[0].classList.contains('toast--info')).toBe(true);
    expect(articles[1].classList.contains('toast--warning')).toBe(true);
    expect(articles[2].classList.contains('toast--critical')).toBe(true);

    const buttons = fixture.nativeElement.querySelectorAll('button');
    expect(buttons).toHaveLength(3);
    expect(buttons[2].getAttribute('aria-label')).toBe('Dismiss notification');
    buttons[2].click();
    expect(dismiss).toHaveBeenCalledWith('crit');
  });

  it('keeps a long body in the document so it can be scrolled', () => {
    const body = `${'A'.repeat(400)} END-OF-BODY ${'B'.repeat(400)}`;
    toasts.set([
      {
        id: 'long',
        title: 'A title that wraps onto more than one line when the toast is narrow',
        body,
        severity: 'Critical',
      },
    ]);
    fixture.detectChanges();

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('END-OF-BODY');
    expect(text).toContain('B'.repeat(40));
    const scroller = fixture.nativeElement.querySelector('.toast__body') as HTMLElement;
    expect(scroller.textContent).toBe(body);
  });
});
