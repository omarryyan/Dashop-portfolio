import { Component, inject } from '@angular/core';
import { LiveNotificationService } from '@core/notifications/live-notification.service';

@Component({
  selector: 'app-notification-toast',
  templateUrl: './notification-toast.component.html',
  styleUrl: './notification-toast.component.scss',
})
export class NotificationToastComponent {
  private readonly live = inject(LiveNotificationService);

  readonly toasts = this.live.toasts;

  dismiss(id: string): void {
    this.live.dismiss(id);
  }
}
