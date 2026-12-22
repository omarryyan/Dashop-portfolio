import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@core/config';
import { User } from './users.models';
import { UsersService } from './users.service';

const URL = `${API_BASE_URL}/api/users`;

const sampleUser: User = {
  id: '1',
  username: 'jdoe',
  firstName: 'John',
  lastName: 'Doe',
  email: 'jdoe@example.com',
  roles: ['Viewer'],
  segments: ['All'],
};

describe('UsersService', () => {
  let service: UsersService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(UsersService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('load fetches users and stores them', () => {
    service.load();
    expect(service.loading()).toBe(true);

    const req = http.expectOne((r) => r.url === URL);
    expect(req.request.method).toBe('GET');
    req.flush([sampleUser]);

    expect(service.users()).toEqual([sampleUser]);
    expect(service.loading()).toBe(false);
    expect(service.error()).toBe('');
  });

  it('load sends trimmed search and sort params', () => {
    service.load({ search: '  jo  ', sortBy: 'email', sortDir: 'desc' });

    const req = http.expectOne((r) => r.url === URL);
    expect(req.request.params.get('search')).toBe('jo');
    expect(req.request.params.get('sortBy')).toBe('email');
    expect(req.request.params.get('sortDir')).toBe('desc');
    req.flush([]);
  });

  it('load omits params that are not set', () => {
    service.load({ search: '   ' });

    const req = http.expectOne((r) => r.url === URL);
    expect(req.request.params.keys()).toEqual([]);
    req.flush([]);
  });

  it('load failure clears users and sets the server message', () => {
    service.load();

    http
      .expectOne((r) => r.url === URL)
      .flush({ message: 'Forbidden thing' }, { status: 400, statusText: 'Bad Request' });

    expect(service.users()).toEqual([]);
    expect(service.loading()).toBe(false);
    expect(service.error()).toBe('Forbidden thing');
  });

  it('load cancels a previous in-flight request so stale responses are ignored', () => {
    service.load({ search: 'first' });
    service.load({ search: 'second' });

    const reqs = http.match((r) => r.url === URL);
    expect(reqs).toHaveLength(2);
    expect(reqs[0].cancelled).toBe(true);
    expect(reqs[1].cancelled).toBe(false);

    reqs[1].flush([sampleUser]);
    expect(service.users()).toEqual([sampleUser]);
    expect(service.loading()).toBe(false);
  });

  it('create posts the payload', () => {
    const payload = {
      username: 'jdoe',
      firstName: 'John',
      lastName: 'Doe',
      email: 'jdoe@example.com',
      password: 'Secret123@',
      roles: ['Viewer'],
      segments: ['All'],
    };

    service.create(payload).subscribe();

    const req = http.expectOne(URL);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(payload);
    req.flush(sampleUser);
  });

  it('update puts the payload to the user id', () => {
    const payload = {
      username: 'jdoe',
      firstName: 'Johnny',
      lastName: 'Doe',
      email: 'jdoe@example.com',
      roles: ['Viewer'],
      segments: ['All'],
    };

    service.update('1', payload).subscribe();

    const req = http.expectOne(`${URL}/1`);
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual(payload);
    req.flush(sampleUser);
  });

  it('delete sends DELETE to the user id', () => {
    service.delete('1').subscribe();

    const req = http.expectOne(`${URL}/1`);
    expect(req.request.method).toBe('DELETE');
    req.flush(null);
  });
});
