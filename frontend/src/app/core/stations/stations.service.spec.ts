import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@core/config';
import { Station } from './stations.models';
import { StationsService } from './stations.service';

const URL = `${API_BASE_URL}/api/stations`;

const sampleStation: Station = {
  id: '1',
  mac: 'AA:BB:CC:DD:EE:01',
  ip: '10.0.0.1',
  switchDetails: 'SW-1',
  operatingSystem: 'Windows',
  faculty: 'Engineering',
  blockType: 'Policy',
  status: 'Blocked',
  releasedUntil: null,
};

describe('StationsService', () => {
  let service: StationsService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(StationsService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
  });

  it('load requests the given status and stores stations', () => {
    service.load('blocked');
    expect(service.loading()).toBe(true);

    const req = http.expectOne((r) => r.url === URL);
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('status')).toBe('blocked');
    req.flush([sampleStation]);

    expect(service.stations()).toEqual([sampleStation]);
    expect(service.loading()).toBe(false);
    expect(service.error()).toBe('');
  });

  it('load uses the released status for the released tab', () => {
    service.load('released');

    const req = http.expectOne((r) => r.url === URL);
    expect(req.request.params.get('status')).toBe('released');
    req.flush([]);
  });

  it('load failure clears stations and sets an error', () => {
    service.load('blocked');

    http.expectOne((r) => r.url === URL).flush(null, { status: 0, statusText: 'Unknown Error' });

    expect(service.stations()).toEqual([]);
    expect(service.loading()).toBe(false);
    expect(service.error()).not.toBe('');
  });

  it('release posts ids and duration', () => {
    const payload = { ids: ['1', '2'], durationHours: 10 as const };

    service.release(payload).subscribe();

    const req = http.expectOne(`${URL}/release`);
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual(payload);
    req.flush([]);
  });
});
