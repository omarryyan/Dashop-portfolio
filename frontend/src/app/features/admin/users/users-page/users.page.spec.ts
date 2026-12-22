import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { vi } from 'vitest';
import { API_BASE_URL } from '@core/config';
import { AuthService } from '@core/auth';
import { CurrentUser } from '@core/auth/auth.models';
import { User } from '@core/users';
import { UsersPage } from './users.page';

const selfUser: User = {
  id: 'u-admin',
  username: 'admin',
  firstName: 'Ada',
  lastName: 'Admin',
  email: 'admin@example.com',
  roles: ['Admin'],
  segments: ['All'],
};

const otherUser: User = {
  id: 'u-other',
  username: 'other',
  firstName: 'Other',
  lastName: 'User',
  email: 'other@example.com',
  roles: ['Viewer'],
  segments: ['All'],
};

function account(): CurrentUser {
  return {
    id: selfUser.id,
    username: selfUser.username,
    email: selfUser.email,
    displayName: 'Ada Admin',
    roles: ['Admin'],
    canReleaseStations: true,
  };
}

describe('UsersPage', () => {
  let fixture: ComponentFixture<UsersPage>;
  let http: HttpTestingController;

  beforeEach(() => {
    vi.spyOn(globalThis, 'setInterval').mockReturnValue(1 as unknown as ReturnType<typeof setInterval>);
    vi.spyOn(globalThis, 'clearInterval').mockImplementation(() => undefined);

    TestBed.configureTestingModule({
      imports: [UsersPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });

    const auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
    auth.login('admin@example.com', 'Admin123@').subscribe();
    http.expectOne(`${API_BASE_URL}/api/auth/login`).flush(account());
    http.expectOne(`${API_BASE_URL}/api/auth/me`).flush(account());

    fixture = TestBed.createComponent(UsersPage);
    fixture.detectChanges();
    http.expectOne((req) => req.url.startsWith(`${API_BASE_URL}/api/users`)).flush([selfUser, otherUser]);
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('disables Remove for the signed-in user and locks that user\'s Admin checkbox', () => {
    const removeButtons = [...fixture.nativeElement.querySelectorAll('.btn--icon-danger')] as HTMLButtonElement[];
    expect(removeButtons.map((button) => button.disabled)).toEqual([true, false]);
    expect(removeButtons[0].title).toBe('You cannot remove your own account.');

    const editButtons = [...fixture.nativeElement.querySelectorAll('.btn--icon:not(.btn--icon-danger)')] as HTMLButtonElement[];
    editButtons[0].click();
    fixture.detectChanges();

    const adminBox = fixture.nativeElement.querySelector('input[type="checkbox"]') as HTMLInputElement;
    expect(adminBox.disabled).toBe(true);

    fixture.nativeElement.querySelector('.btn--outline').click();
    fixture.detectChanges();
    editButtons[1].click();
    fixture.detectChanges();

    const otherAdminBox = fixture.nativeElement.querySelector('input[type="checkbox"]') as HTMLInputElement;
    expect(otherAdminBox.disabled).toBe(false);
  });

  it('shows the backend message when removing another user is rejected', () => {
    const removeButtons = [...fixture.nativeElement.querySelectorAll('.btn--icon-danger')] as HTMLButtonElement[];
    removeButtons[1].click();
    fixture.detectChanges();
    fixture.nativeElement.querySelector('.btn--danger').click();
    fixture.detectChanges();

    http.expectOne(`${API_BASE_URL}/api/users/${otherUser.id}`).flush(
      { message: 'At least one Admin must remain.' },
      { status: 409, statusText: 'Conflict' },
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('[role="alertdialog"] .error').textContent).toContain(
      'At least one Admin must remain.',
    );
  });
});
