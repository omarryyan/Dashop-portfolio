import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@core/config';
import { Station } from '@core/stations';
import { StationsPage } from './stations.page';

const station = (id: string, mac: string): Station => ({
  id,
  mac,
  ip: '10.0.0.1',
  switchDetails: 'sw-1 / Gi1/0/1',
  operatingSystem: 'Windows 11',
  faculty: 'Engineering',
  blockType: 'Policy violation',
  status: 'Blocked',
  releasedUntil: null,
});

describe('StationsPage', () => {
  let fixture: ComponentFixture<StationsPage>;
  let page: StationsPage;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [StationsPage],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();

    fixture = TestBed.createComponent(StationsPage);
    page = fixture.componentInstance;
    http = TestBed.inject(HttpTestingController);
    fixture.componentRef.setInput('status', 'blocked');
    fixture.detectChanges();
  });

  afterEach(() => {
    http.verify();
  });

  it('prunes selected station IDs that are no longer present after a refresh', () => {
    http
      .expectOne(`${API_BASE_URL}/api/stations?status=blocked`)
      .flush([station('s-1', '00:00:00:00:00:01'), station('s-2', '00:00:00:00:00:02')]);
    fixture.detectChanges();

    page.toggleRow('s-1', true);
    page.toggleRow('s-2', true);
    expect(page.selectedCount()).toBe(2);

    page.refreshNow();
    http.expectOne(`${API_BASE_URL}/api/messages`).flush([]);
    http
      .expectOne(`${API_BASE_URL}/api/stations?status=blocked`)
      .flush([station('s-2', '00:00:00:00:00:02')]);
    fixture.detectChanges();

    expect(page.selectedCount()).toBe(1);
    expect(page.isSelected('s-1')).toBe(false);
    expect(page.isSelected('s-2')).toBe(true);
  });
});
