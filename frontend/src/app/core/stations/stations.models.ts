export type StationListStatus = 'blocked' | 'released';

export interface Station {
  id: string;
  mac: string;
  ip: string;
  switchDetails: string;
  operatingSystem: string;
  faculty: string;
  blockType: string;
  status: string;
  releasedUntil: string | null;
}

export interface ReleaseStationsPayload {
  ids: string[];
  durationHours: 1 | 10;
}
