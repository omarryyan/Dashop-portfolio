import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '@core/config';
import { Message } from './messages.models';
import { MessagesService } from './messages.service';

const URL = `${API_BASE_URL}/api/messages`;
const BOARD_VISIBLE_KEY = 'dashop_board_visible';

const sampleMessage: Message = {
  id: '1',
  type: 'info',
  text: '2 Stations released',
  createdAt: '2026-12-02T08:00:00Z',
};

function createService(): { service: MessagesService; http: HttpTestingController } {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting()],
  });

  return {
    service: TestBed.inject(MessagesService),
    http: TestBed.inject(HttpTestingController),
  };
}

describe('MessagesService', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  afterEach(() => {
    localStorage.clear();
  });

  it('load fetches messages and stores them', () => {
    const { service, http } = createService();

    service.load();
    expect(service.loading()).toBe(true);

    const req = http.expectOne(URL);
    expect(req.request.method).toBe('GET');
    req.flush([sampleMessage]);

    expect(service.messages()).toEqual([sampleMessage]);
    expect(service.loading()).toBe(false);
    expect(service.error()).toBe('');
    http.verify();
  });

  it('load failure clears messages and sets an error', () => {
    const { service, http } = createService();

    service.load();
    http.expectOne(URL).flush({ message: 'Boom' }, { status: 500, statusText: 'Server Error' });

    expect(service.messages()).toEqual([]);
    expect(service.loading()).toBe(false);
    expect(service.error()).toBe('Boom');
    http.verify();
  });

  it('load cancels a previous in-flight request so stale responses are ignored', () => {
    const { service, http } = createService();

    service.load();
    service.load();

    const reqs = http.match(URL);
    expect(reqs).toHaveLength(2);
    expect(reqs[0].cancelled).toBe(true);
    expect(reqs[1].cancelled).toBe(false);

    reqs[1].flush([sampleMessage]);
    expect(service.messages()).toEqual([sampleMessage]);
    expect(service.loading()).toBe(false);
    http.verify();
  });

  it('board is visible by default', () => {
    const { service } = createService();

    expect(service.boardVisible()).toBe(true);
  });

  it('toggleBoardVisible flips visibility and persists it', () => {
    const { service } = createService();

    service.toggleBoardVisible();
    expect(service.boardVisible()).toBe(false);
    expect(localStorage.getItem(BOARD_VISIBLE_KEY)).toBe('0');

    service.toggleBoardVisible();
    expect(service.boardVisible()).toBe(true);
    expect(localStorage.getItem(BOARD_VISIBLE_KEY)).toBe('1');
  });

  it('restores a hidden board from storage', () => {
    localStorage.setItem(BOARD_VISIBLE_KEY, '0');
    const { service } = createService();

    expect(service.boardVisible()).toBe(false);
  });
});
