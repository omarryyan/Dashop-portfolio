import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { CreateNotificationRequest, NotificationMessage } from './notifications.models';

@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly http = inject(HttpClient);
  private readonly url = `${API_BASE_URL}/api/notifications`;

  send(request: CreateNotificationRequest): Observable<NotificationMessage> {
    return this.http.post<NotificationMessage>(this.url, request);
  }

  list(): Observable<NotificationMessage[]> {
    return this.http.get<NotificationMessage[]>(this.url);
  }
}
