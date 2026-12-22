import { Component, DestroyRef, computed, inject, input, signal } from '@angular/core';

@Component({
  selector: 'app-countdown-badge',
  templateUrl: './countdown-badge.component.html',
  styleUrl: './countdown-badge.component.scss',
})
export class CountdownBadgeComponent {
  readonly until = input<string | Date | null>(null);

  private readonly now = signal(Date.now());

  readonly label = computed(() => formatRemaining(this.until(), this.now()));

  constructor() {
    const id = window.setInterval(() => this.now.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => window.clearInterval(id));
  }
}

function formatRemaining(until: string | Date | null | undefined, nowMs: number): string {
  if (until == null || until === '') {
    return '—';
  }

  const endMs = typeof until === 'string' ? Date.parse(until) : until.getTime();
  if (Number.isNaN(endMs)) {
    return '—';
  }

  const remaining = endMs - nowMs;
  if (remaining <= 0) {
    return 'Expired';
  }

  const totalSeconds = Math.floor(remaining / 1000);
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  const seconds = totalSeconds % 60;

  if (hours > 0) {
    return `${hours}h ${pad(minutes)}m ${pad(seconds)}s`;
  }
  if (minutes > 0) {
    return `${minutes}m ${pad(seconds)}s`;
  }
  return `${seconds}s`;
}

function pad(value: number): string {
  return value.toString().padStart(2, '0');
}
