import type { NotificationSeverity } from '@core/notifications/notification.model';

export type { NotificationMessage, NotificationSeverity } from '@core/notifications/notification.model';

/** Body sent to POST /api/notifications. The API sets id, createdAt, and sentBy. */
export interface CreateNotificationRequest {
  title: string;
  body: string;
  severity: NotificationSeverity | string;
}
