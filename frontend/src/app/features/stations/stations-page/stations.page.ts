import {
  Component,
  DestroyRef,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { AuthService } from '@core/auth';
import { readApiError } from '@core/http';
import { MessagesService } from '@core/messages';
import { Station, StationListStatus, StationsService } from '@core/stations';
import { CountdownBadgeComponent } from '../../../shared/countdown-badge/countdown-badge.component';

type StationColumnKey =
  'mac' | 'ip' | 'switchDetails' | 'operatingSystem' | 'faculty' | 'blockType' | 'releaseTime';

interface StationColumn {
  key: StationColumnKey;
  label: string;
}

const BASE_COLUMNS: StationColumn[] = [
  { key: 'mac', label: 'Mac' },
  { key: 'ip', label: 'IP' },
  { key: 'switchDetails', label: 'Switch details' },
  { key: 'operatingSystem', label: 'Operating system' },
  { key: 'faculty', label: 'Faculty' },
  { key: 'blockType', label: 'Block type' },
];

const RELEASE_COLUMN: StationColumn = { key: 'releaseTime', label: 'Release time' };

const AUTO_REFRESH_MS = 10_000;

@Component({
  selector: 'app-stations-page',
  imports: [FormsModule, CountdownBadgeComponent],
  templateUrl: './stations.page.html',
  styleUrl: './stations.page.scss',
})
export class StationsPage {
  private readonly stationsService = inject(StationsService);
  private readonly messagesService = inject(MessagesService);
  private readonly authService = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly columnsMenu = viewChild<ElementRef<HTMLElement>>('columnsMenu');

  /** Bound from the `:status` route param via `withComponentInputBinding()` (blocked | released). */
  readonly status = input.required<StationListStatus>();

  readonly canReleaseStations = this.authService.canReleaseStations;
  readonly stations = this.stationsService.stations;
  readonly loading = this.stationsService.loading;
  readonly listError = this.stationsService.error;

  readonly search = signal('');
  readonly sortKey = signal<StationColumnKey>('mac');
  readonly sortDir = signal<'asc' | 'desc'>('asc');
  readonly selectedIds = signal<Set<string>>(new Set());
  readonly visibleKeys = signal<Set<StationColumnKey>>(
    new Set(BASE_COLUMNS.map((column) => column.key)),
  );
  readonly columnsOpen = signal(false);
  readonly actionError = signal('');
  readonly releaseFeedback = signal('');
  readonly releaseBusy = signal(false);
  /** True after the Refresh button is pressed, until loading ends; only then is the status announced. */
  readonly manualRefresh = signal(false);
  readonly autoRefresh = signal(false);
  readonly refreshLabel = computed(() =>
    this.autoRefresh() ? `Refresh: Every 10 s (on)` : 'Refresh: Every 10 s (off)',
  );

  readonly availableColumns = computed(() =>
    this.status() === 'released' ? [...BASE_COLUMNS, RELEASE_COLUMN] : BASE_COLUMNS,
  );

  readonly visibleColumns = computed(() => {
    const visible = this.visibleKeys();
    return this.availableColumns().filter((column) => visible.has(column.key));
  });

  readonly filteredStations = computed(() => {
    const term = this.search().trim().toLowerCase();
    let rows = this.stations();

    if (term) {
      rows = rows.filter((station) => matchesSearch(station, term));
    }

    const key = this.sortKey();
    const descending = this.sortDir() === 'desc';
    return [...rows].sort((a, b) => compareStations(a, b, key, descending));
  });

  readonly allVisibleSelected = computed(() => {
    const rows = this.filteredStations();
    if (rows.length === 0) {
      return false;
    }
    const selected = this.selectedIds();
    return rows.every((station) => selected.has(station.id));
  });

  readonly selectedCount = computed(() => this.selectedIds().size);

  private refreshTimer: number | null = null;
  private feedbackTimer: number | null = null;

  constructor() {
    effect(() => {
      const status = this.status();
      untracked(() => {
        this.search.set('');
        this.selectedIds.set(new Set());
        this.actionError.set('');
        this.clearReleaseFeedback();
        this.columnsOpen.set(false);
        this.visibleKeys.set(defaultVisibleKeys(status));
        this.sortKey.set('mac');
        this.sortDir.set('asc');
        this.stationsService.load(status);
        this.restartAutoRefresh();
      });
    });

    effect(() => {
      if (!this.loading()) {
        this.manualRefresh.set(false);
      }
    });

    effect(() => {
      const present = new Set(this.stations().map((station) => station.id));
      untracked(() => {
        const current = this.selectedIds();
        if (current.size === 0) {
          return;
        }
        const kept = new Set([...current].filter((id) => present.has(id)));
        if (kept.size !== current.size) {
          this.selectedIds.set(kept);
        }
      });
    });

    const onDocumentClick = (event: MouseEvent) => {
      if (!this.columnsOpen()) {
        return;
      }
      const root = this.columnsMenu()?.nativeElement;
      if (root && !root.contains(event.target as Node)) {
        this.columnsOpen.set(false);
      }
    };
    const onDocumentKeydown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && this.columnsOpen()) {
        this.columnsOpen.set(false);
      }
    };
    const onVisibilityChange = () => {
      if (document.hidden) {
        this.stopAutoRefreshTimer();
      } else {
        this.startAutoRefreshTimer();
      }
    };
    document.addEventListener('click', onDocumentClick);
    document.addEventListener('keydown', onDocumentKeydown);
    document.addEventListener('visibilitychange', onVisibilityChange);
    this.destroyRef.onDestroy(() => {
      document.removeEventListener('click', onDocumentClick);
      document.removeEventListener('keydown', onDocumentKeydown);
      document.removeEventListener('visibilitychange', onVisibilityChange);
      this.stopAutoRefreshTimer();
      this.clearReleaseFeedback();
    });
  }

  refreshNow(): void {
    // The button keeps its label and look while loading, so ignore extra clicks instead of disabling it.
    if (this.loading()) {
      return;
    }
    this.manualRefresh.set(true);
    this.stationsService.load(this.status());
    this.messagesService.load();
    this.restartAutoRefresh();
  }

  toggleAutoRefresh(): void {
    this.autoRefresh.update((on) => !on);
    this.restartAutoRefresh();
  }

  private restartAutoRefresh(): void {
    this.stopAutoRefreshTimer();
    this.startAutoRefreshTimer();
  }

  private startAutoRefreshTimer(): void {
    if (!this.autoRefresh() || document.hidden || this.refreshTimer != null) {
      return;
    }
    this.refreshTimer = window.setInterval(() => {
      this.stationsService.load(this.status());
      this.messagesService.load();
    }, AUTO_REFRESH_MS);
  }

  private stopAutoRefreshTimer(): void {
    if (this.refreshTimer != null) {
      window.clearInterval(this.refreshTimer);
      this.refreshTimer = null;
    }
  }

  toggleSort(key: StationColumnKey): void {
    if (this.sortKey() === key) {
      this.sortDir.update((dir) => (dir === 'asc' ? 'desc' : 'asc'));
      return;
    }
    this.sortKey.set(key);
    this.sortDir.set('asc');
  }

  toggleColumn(key: StationColumnKey, checked: boolean): void {
    if (!checked && this.isLastVisibleColumn(key)) {
      return;
    }

    this.visibleKeys.update((current) => {
      const next = new Set(current);
      if (checked) {
        next.add(key);
      } else {
        next.delete(key);
      }
      return next;
    });
  }

  isColumnVisible(key: StationColumnKey): boolean {
    return this.visibleKeys().has(key);
  }

  isLastVisibleColumn(key: StationColumnKey): boolean {
    return this.visibleKeys().size === 1 && this.visibleKeys().has(key);
  }

  toggleColumnsPanel(): void {
    this.columnsOpen.update((open) => !open);
  }

  isSelected(id: string): boolean {
    return this.selectedIds().has(id);
  }

  toggleRow(id: string, checked: boolean): void {
    this.selectedIds.update((current) => {
      const next = new Set(current);
      if (checked) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  toggleAllVisible(checked: boolean): void {
    this.selectedIds.update((current) => {
      const next = new Set(current);
      for (const station of this.filteredStations()) {
        if (checked) {
          next.add(station.id);
        } else {
          next.delete(station.id);
        }
      }
      return next;
    });
  }

  cellValue(station: Station, key: StationColumnKey): string {
    switch (key) {
      case 'mac':
        return station.mac;
      case 'ip':
        return station.ip;
      case 'switchDetails':
        return station.switchDetails;
      case 'operatingSystem':
        return station.operatingSystem;
      case 'faculty':
        return station.faculty;
      case 'blockType':
        return station.blockType;
      case 'releaseTime':
        return station.releasedUntil ?? '';
    }
  }

  releaseSelected(durationHours: 1 | 10): void {
    const ids = [...this.selectedIds()];
    if (ids.length === 0 || this.releaseBusy()) {
      return;
    }

    this.releaseBusy.set(true);
    this.actionError.set('');
    this.clearReleaseFeedback();

    this.stationsService
      .release({ ids, durationHours })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.releaseBusy.set(false);
          this.selectedIds.set(new Set());
          const count = ids.length;
          this.showReleaseFeedback(`${count} ${count === 1 ? 'station' : 'stations'} released`);
          this.stationsService.load(this.status());
          this.messagesService.load();
        },
        error: (err: unknown) => {
          this.releaseBusy.set(false);
          this.actionError.set(readApiError(err, 'Failed to release stations.'));
        },
      });
  }

  private showReleaseFeedback(message: string): void {
    this.clearReleaseFeedback();
    this.releaseFeedback.set(message);
    this.feedbackTimer = window.setTimeout(() => {
      this.releaseFeedback.set('');
      this.feedbackTimer = null;
    }, 4000);
  }

  private clearReleaseFeedback(): void {
    if (this.feedbackTimer != null) {
      window.clearTimeout(this.feedbackTimer);
      this.feedbackTimer = null;
    }
    this.releaseFeedback.set('');
  }
}

function defaultVisibleKeys(status: StationListStatus): Set<StationColumnKey> {
  const keys = BASE_COLUMNS.map((column) => column.key);
  if (status === 'released') {
    keys.push('releaseTime');
  }
  return new Set(keys);
}

function matchesSearch(station: Station, term: string): boolean {
  return (
    station.mac.toLowerCase().includes(term) ||
    station.ip.toLowerCase().includes(term) ||
    station.switchDetails.toLowerCase().includes(term) ||
    station.operatingSystem.toLowerCase().includes(term) ||
    station.faculty.toLowerCase().includes(term) ||
    station.blockType.toLowerCase().includes(term)
  );
}

function compareStations(
  a: Station,
  b: Station,
  key: StationColumnKey,
  descending: boolean,
): number {
  const left = sortValue(a, key);
  const right = sortValue(b, key);
  const result = left.localeCompare(right, undefined, { sensitivity: 'base' });
  return descending ? -result : result;
}

function sortValue(station: Station, key: StationColumnKey): string {
  if (key === 'releaseTime') {
    return station.releasedUntil ?? '';
  }
  return station[key] ?? '';
}
