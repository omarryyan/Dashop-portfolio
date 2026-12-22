import { CanMatchFn, Routes } from '@angular/router';
import { adminGuard, authGuard, guestGuard } from '@core/auth';
import { AdminShellPage } from '@features/admin/admin-shell/admin-shell.page';
import { RolesViewPage } from '@features/admin/roles-view/roles-view.page';
import { SegmentsViewPage } from '@features/admin/segments-view/segments-view.page';
import { NotificationsPage } from '@features/admin/notifications';
import { UsersPage } from '@features/admin/users';
import { LoginPage } from '@features/login/login-page/login.page';
import { StationsPage, StationsShellPage } from '@features/stations';
import { LayoutComponent } from '@app/layout/layout/layout.component';

/** Only `/stations/blocked` and `/stations/released` are valid tabs; anything else falls through to `**`. */
const stationsStatusMatch: CanMatchFn = (_route, segments) =>
  segments[0]?.path === 'blocked' || segments[0]?.path === 'released';

export const routes: Routes = [
  {
    path: 'login',
    component: LoginPage,
    canActivate: [guestGuard],
    data: { title: 'Log in' },
  },
  {
    path: '',
    component: LayoutComponent,
    canActivate: [authGuard],
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'stations/blocked' },
      {
        path: 'stations',
        component: StationsShellPage,
        data: { title: 'Stations' },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'blocked' },
          // One route for both tabs: `:status` is bound to StationsPage's `status` input,
          // so switching tabs reuses the page instead of rebuilding it.
          { path: ':status', component: StationsPage, canMatch: [stationsStatusMatch] },
        ],
      },
      {
        path: 'admin',
        component: AdminShellPage,
        canActivate: [adminGuard],
        canActivateChild: [adminGuard],
        data: { title: 'Admin settings' },
        children: [
          { path: '', pathMatch: 'full', redirectTo: 'users' },
          { path: 'users', component: UsersPage, data: { title: 'Users' } },
          { path: 'roles', component: RolesViewPage, data: { title: 'Roles' } },
          { path: 'segments', component: SegmentsViewPage, data: { title: 'Segments' } },
          {
            path: 'notifications',
            component: NotificationsPage,
            data: { title: 'System notifications' },
          },
        ],
      },
    ],
  },
  { path: '**', redirectTo: '/stations/blocked' },
];
