import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { API_BASE_URL } from '@core/config';
import { LoginPage } from './login.page';

describe('LoginPage', () => {
  let page: LoginPage;
  let http: HttpTestingController;
  let router: Router;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [LoginPage],
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    page = TestBed.createComponent(LoginPage).componentInstance;
    http = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('is invalid when empty', () => {
    expect(page.form.valid).toBe(false);
    expect(page.form.controls.email.hasError('required')).toBe(true);
    expect(page.form.controls.password.hasError('required')).toBe(true);
  });

  it('rejects a malformed email', () => {
    page.form.setValue({ email: 'not-an-email', password: 'secret' });

    expect(page.form.controls.email.hasError('email')).toBe(true);
    expect(page.form.valid).toBe(false);
  });

  it('is valid with an email and a password', () => {
    page.form.setValue({ email: 'admin@gmail.com', password: 'Admin123@' });

    expect(page.form.valid).toBe(true);
  });

  it('does not call the API when the form is invalid', () => {
    page.submit();

    http.expectNone(`${API_BASE_URL}/api/auth/login`);
    expect(page.submitted()).toBe(true);
    expect(page.submitting()).toBe(false);
  });

  it('hides client validation until the first submit', () => {
    page.form.controls.email.markAsTouched();
    page.form.controls.password.markAsTouched();

    expect(page.submitted()).toBe(false);
  });

  it('shows the server message when login fails', () => {
    page.form.setValue({ email: 'admin@gmail.com', password: 'wrong' });

    page.submit();
    http
      .expectOne(`${API_BASE_URL}/api/auth/login`)
      .flush({ message: 'Invalid email or password.' }, { status: 401, statusText: 'Unauthorized' });

    expect(page.errorMessage()).toBe('Invalid email or password.');
    expect(page.submitting()).toBe(false);
  });

  it('navigates to the stations page after a successful login', () => {
    const navigate = vi.spyOn(router, 'navigateByUrl').mockResolvedValue(true);
    page.form.setValue({ email: 'admin@gmail.com', password: 'Admin123@' });

    page.submit();
    const account = {
      id: 'u-admin',
      username: 'admin',
      email: 'admin@gmail.com',
      displayName: 'Admin User',
      roles: ['Admin'],
      canReleaseStations: true,
    };
    http.expectOne(`${API_BASE_URL}/api/auth/login`).flush(account);
    http.expectOne(`${API_BASE_URL}/api/auth/me`).flush(account, {
      headers: { 'X-CSRF-TOKEN': 'csrf-auth' },
    });

    expect(navigate).toHaveBeenCalledWith('/stations/blocked');
    expect(page.errorMessage()).toBe('');
  });
});
