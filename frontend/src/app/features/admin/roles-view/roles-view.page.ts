import { Component, computed, inject, OnInit } from '@angular/core';
import { UsersService } from '@core/users';

@Component({
  selector: 'app-roles-view-page',
  templateUrl: './roles-view.page.html',
  styleUrl: './roles-view.page.scss',
})
export class RolesViewPage implements OnInit {
  readonly usersService = inject(UsersService);

  readonly roles = computed(() => {
    const set = new Set<string>();
    for (const user of this.usersService.users()) {
      for (const role of user.roles) {
        set.add(role);
      }
    }
    return [...set].sort((a, b) => a.localeCompare(b));
  });

  ngOnInit(): void {
    this.usersService.load({ sortBy: 'username', sortDir: 'asc' });
  }
}
