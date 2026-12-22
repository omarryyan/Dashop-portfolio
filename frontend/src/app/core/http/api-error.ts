import { HttpErrorResponse } from '@angular/common/http';

export function readApiError(err: unknown, fallback = 'Request failed.'): string {
  if (err instanceof HttpErrorResponse) {
    const body = err.error;
    if (typeof body === 'object' && body && 'message' in body) {
      const message = (body as { message?: unknown }).message;
      if (typeof message === 'string' && message.length > 0) {
        return message;
      }
    }
    if (err.status === 0) {
      return 'Cannot reach the API. Is the backend running?';
    }
    if (err.status === 403) {
      return 'You do not have permission to perform this action.';
    }
  }

  return fallback;
}
