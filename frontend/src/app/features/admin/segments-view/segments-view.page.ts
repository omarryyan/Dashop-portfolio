import { Component, computed, inject, OnInit } from '@angular/core';
import { UsersService } from '@core/users';

@Component({
  selector: 'app-segments-view-page',
  templateUrl: './segments-view.page.html',
  styleUrl: './segments-view.page.scss',
})
export class SegmentsViewPage implements OnInit {
  readonly usersService = inject(UsersService);

  readonly segments = computed(() => {
    const set = new Set<string>();
    for (const user of this.usersService.users()) {
      for (const segment of user.segments) {
        set.add(segment);
      }
    }
    return [...set].sort((a, b) => a.localeCompare(b));
  });

  ngOnInit(): void {
    this.usersService.load({ sortBy: 'username', sortDir: 'asc' });
  }
}
