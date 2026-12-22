import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, Subscription } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { readApiError } from '@core/http';
import { CreateUserPayload, UpdateUserPayload, User, UsersQuery } from './users.models';

@Injectable({ providedIn: 'root' })
export class UsersService {
  private readonly http = inject(HttpClient);

  private readonly usersSignal = signal<User[]>([]);
  private readonly loadingSignal = signal(false);
  private readonly errorSignal = signal('');

  readonly users = this.usersSignal.asReadonly();
  readonly loading = this.loadingSignal.asReadonly();
  readonly error = this.errorSignal.asReadonly();

  private request: Subscription | null = null;

  load(query: UsersQuery = {}): void {
    // Only the latest request may update the list (a slow reply from an earlier search/sort must not overwrite it).
    this.request?.unsubscribe();
    this.loadingSignal.set(true);
    this.errorSignal.set('');

    let params = new HttpParams();
    if (query.search?.trim()) {
      params = params.set('search', query.search.trim());
    }
    if (query.sortBy) {
      params = params.set('sortBy', query.sortBy);
    }
    if (query.sortDir) {
      params = params.set('sortDir', query.sortDir);
    }

    this.request = this.http.get<User[]>(`${API_BASE_URL}/api/users`, { params }).subscribe({
      next: (users) => {
        this.usersSignal.set(users);
        this.loadingSignal.set(false);
      },
      error: (err: unknown) => {
        this.usersSignal.set([]);
        this.loadingSignal.set(false);
        this.errorSignal.set(readApiError(err, 'Failed to load users.'));
      },
    });
  }

  create(payload: CreateUserPayload): Observable<User> {
    return this.http.post<User>(`${API_BASE_URL}/api/users`, payload);
  }

  update(id: string, payload: UpdateUserPayload): Observable<User> {
    return this.http.put<User>(`${API_BASE_URL}/api/users/${id}`, payload);
  }

  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${API_BASE_URL}/api/users/${id}`);
  }
}
