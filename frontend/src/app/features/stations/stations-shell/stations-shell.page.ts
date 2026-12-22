import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { LiveNotificationService } from '@core/notifications';
import { NotificationToastComponent } from '../../../shared/notification-toast/notification-toast.component';

/** Stations card with the Blocked / Temporary released tabs; the active tab renders in the outlet. */
@Component({
  selector: 'app-stations-shell-page',
  imports: [RouterLink, RouterLinkActive, RouterOutlet, NotificationToastComponent],
  templateUrl: './stations-shell.page.html',
  styleUrl: './stations-shell.page.scss',
})
export class StationsShellPage implements OnInit, OnDestroy {
  private readonly live = inject(LiveNotificationService);

  ngOnInit(): void {
    this.live.start();
  }

  ngOnDestroy(): void {
    this.live.stop();
  }
}
