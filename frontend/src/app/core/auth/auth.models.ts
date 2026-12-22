export interface LoginRequest {
  email: string;
  password: string;
}

export interface CurrentUser {
  id: string;
  username: string;
  email: string;
  displayName: string;
  roles: string[];
  canReleaseStations: boolean;
}

export const CSRF_HEADER = 'X-CSRF-TOKEN';
