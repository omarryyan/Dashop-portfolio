import { DestroyRef, Component, inject, signal } from '@angular/core';
import { Subscription } from 'rxjs';
import { readApiError } from '@core/http';
import { NotificationDialogComponent } from './notification-dialog.component';
import { NotificationService } from './notification.service';
import { CreateNotificationRequest, NotificationMessage } from './notifications.models';

const SUCCESS_MESSAGE_MS = 4000;

@Component({
  selector: 'app-notifications-page',
  imports: [NotificationDialogComponent],
  templateUrl: './notifications.page.html',
  styleUrl: './notifications.page.scss',
})
export class NotificationsPage {
  private readonly notificationsApi = inject(NotificationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly dialogOpen = signal(false);
  readonly sending = signal(false);
  readonly sendSuccess = signal('');
  readonly sendError = signal('');

  readonly rows = signal<NotificationMessage[]>([]);
  readonly loading = signal(false);
  /** True only after a GET succeeds, including an empty list. */
  readonly loaded = signal(false);
  readonly listError = signal('');

  private sendRequest: Subscription | null = null;
  private listRequest: Subscription | null = null;
  private successTimer: number | null = null;

  constructor() {
    this.destroyRef.onDestroy(() => {
      this.sendRequest?.unsubscribe();
      this.listRequest?.unsubscribe();
      this.clearSuccessTimer();
    });
  }

  openAdd(): void {
    if (this.dialogOpen() || this.sending()) {
      return;
    }
    this.sendError.set('');
    this.dialogOpen.set(true);
  }

  closeDialog(): void {
    if (this.sending()) {
      return;
    }
    this.sendError.set('');
    this.dialogOpen.set(false);
  }

  send(request: CreateNotificationRequest): void {
    if (this.sending()) {
      return;
    }

    this.sendError.set('');
    this.clearSuccess();
    this.sending.set(true);
    this.sendRequest?.unsubscribe();
    this.sendRequest = this.notificationsApi.send(request).subscribe({
      next: () => {
        this.sending.set(false);
        this.dialogOpen.set(false);
        this.showSuccess('Notification sent.');
      },
      error: (err: unknown) => {
        this.sending.set(false);
        this.sendError.set(readApiError(err, 'Failed to send the notification.'));
      },
    });
  }

  showNotifications(): void {
    this.listRequest?.unsubscribe();
    this.loading.set(true);
    this.listError.set('');

    this.listRequest = this.notificationsApi.list().subscribe({
      next: (items) => {
        this.rows.set(items);
        this.loaded.set(true);
        this.loading.set(false);
      },
      error: (err: unknown) => {
        this.loading.set(false);
        this.listError.set(readApiError(err, 'Failed to load notifications.'));
      },
    });
  }

  formatCreatedAt(value: string): string {
    const date = new Date(value);
    return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
  }

  severityClass(severity: string): string {
    const known = severity.toLowerCase();
    if (known === 'info' || known === 'warning' || known === 'critical') {
      return `severity severity--${known}`;
    }
    return 'severity';
  }

  emptyMessage(): string {
    if (this.loading() && this.rows().length === 0) {
      return 'Loading notifications…';
    }
    if (this.loaded() && this.rows().length === 0) {
      return 'No notifications.';
    }
    return 'Click Show notifications to retrieve the latest notifications.';
  }

  private showSuccess(message: string): void {
    this.clearSuccessTimer();
    this.sendSuccess.set(message);
    this.successTimer = window.setTimeout(() => {
      this.sendSuccess.set('');
      this.successTimer = null;
    }, SUCCESS_MESSAGE_MS);
  }

  private clearSuccess(): void {
    this.clearSuccessTimer();
    this.sendSuccess.set('');
  }

  private clearSuccessTimer(): void {
    if (this.successTimer != null) {
      window.clearTimeout(this.successTimer);
      this.successTimer = null;
    }
  }
}
