export type NotificationSeverity = 'Info' | 'Warning' | 'Critical';

/** One record returned by the notifications API and pushed by the live hub. */
export interface NotificationMessage {
  id: string;
  title: string;
  body: string;
  severity: string;
  createdAt: string;
  sentBy: string;
}
