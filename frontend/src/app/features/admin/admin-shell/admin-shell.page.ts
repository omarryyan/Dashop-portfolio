import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';

/** Admin settings heading, secondary menu, and outlet. Stays mounted across Users, Roles, Segments, and System notifications. */
@Component({
  selector: 'app-admin-shell-page',
  imports: [RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './admin-shell.page.html',
  styleUrl: './admin-shell.page.scss',
})
export class AdminShellPage {
  private readonly router = inject(Router);

  /** Leaf route title (Users, Roles, Segments, or System notifications) for the breadcrumb. */
  sectionTitle(): string {
    let route = this.router.routerState.root;
    let title = 'Users';

    while (route.firstChild) {
      route = route.firstChild;
      if (typeof route.snapshot.data['title'] === 'string') {
        title = route.snapshot.data['title'];
      }
    }

    return title === 'Admin settings' ? 'Users' : title;
  }
}
