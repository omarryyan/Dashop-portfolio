import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { readApiError } from '@core/http';
import { ReleaseStationsPayload, Station, StationListStatus } from './stations.models';

@Injectable({ providedIn: 'root' })
export class StationsService {
  private readonly http = inject(HttpClient);

  private readonly stationsSignal = signal<Station[]>([]);
  private readonly loadingSignal = signal(false);
  private readonly errorSignal = signal('');

  readonly stations = this.stationsSignal.asReadonly();
  readonly loading = this.loadingSignal.asReadonly();
  readonly error = this.errorSignal.asReadonly();

  private loadedStatus: StationListStatus | null = null;
  private request: Subscription | null = null;

  load(status: StationListStatus): void {
    // Only the latest request may update the list (a slow reply for the previous tab must not overwrite it).
    this.request?.unsubscribe();

    // Switching tabs: drop the other tab's rows. Same-tab refreshes keep the rows to avoid flicker.
    if (this.loadedStatus !== status) {
      this.stationsSignal.set([]);
      this.loadedStatus = status;
    }
    this.loadingSignal.set(true);
    this.errorSignal.set('');

    const params = new HttpParams().set('status', status);
    this.request = this.http.get<Station[]>(`${API_BASE_URL}/api/stations`, { params }).subscribe({
      next: (stations) => {
        this.stationsSignal.set(stations);
        this.loadingSignal.set(false);
      },
      error: (err: unknown) => {
        this.stationsSignal.set([]);
        this.loadingSignal.set(false);
        this.errorSignal.set(readApiError(err, 'Failed to load stations.'));
      },
    });
  }

  release(payload: ReleaseStationsPayload): Observable<Station[]> {
    return this.http.post<Station[]>(`${API_BASE_URL}/api/stations/release`, payload);
  }
}
