import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { API_BASE_URL } from '@core/config';
import { readApiError } from '@core/http';
import { Message } from './messages.models';

const BOARD_VISIBLE_KEY = 'dashop_board_visible';

@Injectable({ providedIn: 'root' })
export class MessagesService {
  private readonly http = inject(HttpClient);

  private readonly messagesSignal = signal<Message[]>([]);
  private readonly loadingSignal = signal(false);
  private readonly errorSignal = signal('');
  private readonly boardVisibleSignal = signal(readBoardVisible());

  readonly messages = this.messagesSignal.asReadonly();
  readonly loading = this.loadingSignal.asReadonly();
  readonly error = this.errorSignal.asReadonly();
  readonly boardVisible = this.boardVisibleSignal.asReadonly();

  private request: Subscription | null = null;

  load(): void {
    // Only the latest request may update the board.
    this.request?.unsubscribe();
    this.loadingSignal.set(true);
    this.errorSignal.set('');

    this.request = this.http.get<Message[]>(`${API_BASE_URL}/api/messages`).subscribe({
      next: (messages) => {
        this.messagesSignal.set(messages);
        this.loadingSignal.set(false);
      },
      error: (err: unknown) => {
        this.messagesSignal.set([]);
        this.loadingSignal.set(false);
        this.errorSignal.set(readApiError(err, 'Failed to load messages.'));
      },
    });
  }

  toggleBoardVisible(): void {
    const next = !this.boardVisibleSignal();
    this.boardVisibleSignal.set(next);
    try {
      localStorage.setItem(BOARD_VISIBLE_KEY, next ? '1' : '0');
    } catch {
      // Ignore storage failures; visibility still toggles for this session.
    }
  }
}

function readBoardVisible(): boolean {
  try {
    return localStorage.getItem(BOARD_VISIBLE_KEY) !== '0';
  } catch {
    return true;
  }
}
