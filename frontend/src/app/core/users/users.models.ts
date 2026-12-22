export interface User {
  id: string;
  username: string;
  firstName: string;
  lastName: string;
  email: string;
  roles: string[];
  segments: string[];
}

export interface CreateUserPayload {
  username: string;
  firstName: string;
  lastName: string;
  email: string;
  password: string;
  roles: string[];
  segments: string[];
}

export interface UpdateUserPayload {
  username: string;
  firstName: string;
  lastName: string;
  email: string;
  roles: string[];
  segments: string[];
}

export interface UsersQuery {
  search?: string;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
}

/** Seeded options for add/edit dialogs (read-only admin lists use live distinct values). */
export const KNOWN_ROLES = ['Admin', 'Operator', 'Viewer'] as const;
export const KNOWN_SEGMENTS = ['All', 'Engineering', 'Science', 'Arts'] as const;
