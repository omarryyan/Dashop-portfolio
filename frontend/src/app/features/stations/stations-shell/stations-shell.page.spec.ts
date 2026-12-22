import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { LiveNotificationService } from '@core/notifications';
import { StationsShellPage } from './stations-shell.page';

describe('StationsShellPage', () => {
  it('starts live notifications with the shell and stops them when it is destroyed', () => {
    const live = {
      start: vi.fn(),
      stop: vi.fn(),
      dismiss: vi.fn(),
      toasts: signal([]).asReadonly(),
    };

    TestBed.configureTestingModule({
      providers: [provideRouter([]), { provide: LiveNotificationService, useValue: live }],
    });
    const fixture = TestBed.createComponent(StationsShellPage);
    fixture.detectChanges();

    expect(live.start).toHaveBeenCalledOnce();
    fixture.destroy();
    expect(live.stop).toHaveBeenCalledOnce();
  });
});
