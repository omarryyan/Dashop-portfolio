import { Component, OnInit, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from '@core/auth';
import { LiveNotificationService } from '@core/notifications';
import { MessagesService } from '@core/messages';
import { MessageBoardComponent } from '../message-board/message-board.component';

@Component({
  selector: 'app-layout',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MessageBoardComponent],
  templateUrl: './layout.component.html',
  styleUrl: './layout.component.scss',
})
export class LayoutComponent implements OnInit {
  private readonly auth = inject(AuthService);
  private readonly live = inject(LiveNotificationService);
  private readonly messagesService = inject(MessagesService);
  private readonly router = inject(Router);

  readonly displayName = this.auth.displayName;
  readonly role = this.auth.role;
  readonly isAdmin = this.auth.isAdmin;
  readonly boardVisible = this.messagesService.boardVisible;

  ngOnInit(): void {
    this.messagesService.load();
  }

  breadcrumb(): string {
    let route = this.router.routerState.root;
    let title = 'DASHOP';

    while (route.firstChild) {
      route = route.firstChild;
      if (typeof route.snapshot.data['title'] === 'string') {
        title = route.snapshot.data['title'];
      }
    }

    return title;
  }

  toggleBoard(): void {
    this.messagesService.toggleBoardVisible();
  }

  logout(): void {
    this.live.stop();
    this.auth.logout().subscribe(() => {
      void this.router.navigateByUrl('/login');
    });
  }
}
