import { HttpErrorResponse } from '@angular/common/http';
import { readApiError } from './api-error';

describe('readApiError', () => {
  it('returns the server message when present', () => {
    const err = new HttpErrorResponse({ status: 409, error: { message: 'Email already exists.' } });

    expect(readApiError(err, 'fallback')).toBe('Email already exists.');
  });

  it('explains an unreachable API when status is 0', () => {
    const err = new HttpErrorResponse({ status: 0 });

    expect(readApiError(err, 'fallback')).toBe('Cannot reach the API. Is the backend running?');
  });

  it('explains a 403 without a message', () => {
    const err = new HttpErrorResponse({ status: 403 });

    expect(readApiError(err, 'fallback')).toBe(
      'You do not have permission to perform this action.',
    );
  });

  it('ignores an empty server message', () => {
    const err = new HttpErrorResponse({ status: 500, error: { message: '' } });

    expect(readApiError(err, 'fallback')).toBe('fallback');
  });

  it('returns the fallback for other errors', () => {
    expect(readApiError(new Error('x'), 'fallback')).toBe('fallback');
    expect(readApiError(null)).toBe('Request failed.');
  });
});
