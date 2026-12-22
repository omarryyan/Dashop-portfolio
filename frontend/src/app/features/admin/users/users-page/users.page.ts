import { Component, DestroyRef, computed, inject, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { AuthService } from '@core/auth';
import { readApiError } from '@core/http';
import { MessagesService } from '@core/messages';
import { User, UsersService } from '@core/users';
import {
  UserDialogComponent,
  UserDialogMode,
  UserDialogSave,
} from '../user-dialog/user-dialog.component';
import { ConfirmDialogComponent } from '../../../../shared/confirm-dialog/confirm-dialog.component';

@Component({
  selector: 'app-users-page',
  imports: [FormsModule, UserDialogComponent, ConfirmDialogComponent],
  templateUrl: './users.page.html',
  styleUrl: './users.page.scss',
})
export class UsersPage implements OnInit {
  private readonly usersService = inject(UsersService);
  private readonly messagesService = inject(MessagesService);
  private readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);

  readonly currentUserId = computed(() => this.auth.user()?.id ?? '');

  readonly users = this.usersService.users;
  readonly loading = this.usersService.loading;
  readonly listError = this.usersService.error;

  readonly search = signal('');
  readonly dialogOpen = signal(false);
  readonly dialogMode = signal<UserDialogMode>('add');
  readonly dialogUser = signal<User | null>(null);
  readonly lockOwnAdmin = computed(() => {
    const current = this.auth.user();
    const editing = this.dialogUser();
    return !!current && !!editing && current.id === editing.id && current.roles.includes('Admin');
  });
  readonly dialogError = signal('');
  readonly dialogBusy = signal(false);

  readonly confirmOpen = signal(false);
  readonly confirmUser = signal<User | null>(null);
  readonly confirmBusy = signal(false);
  readonly confirmError = signal('');

  ngOnInit(): void {
    this.reload();
  }

  reload(): void {
    this.usersService.load({
      search: this.search(),
      sortBy: 'username',
      sortDir: 'asc',
    });
  }

  onSearchSubmit(event: Event): void {
    event.preventDefault();
    this.reload();
  }

  openAdd(): void {
    this.dialogMode.set('add');
    this.dialogUser.set(null);
    this.dialogError.set('');
    this.dialogOpen.set(true);
  }

  openEdit(user: User): void {
    this.dialogMode.set('edit');
    this.dialogUser.set(user);
    this.dialogError.set('');
    this.dialogOpen.set(true);
  }

  closeDialog(): void {
    if (this.dialogBusy()) {
      return;
    }
    this.dialogOpen.set(false);
  }

  saveUser(payload: UserDialogSave): void {
    this.dialogBusy.set(true);
    this.dialogError.set('');

    const request$ =
      this.dialogMode() === 'add'
        ? this.usersService.create({
            username: payload.username,
            firstName: payload.firstName,
            lastName: payload.lastName,
            email: payload.email,
            password: payload.password ?? '',
            roles: payload.roles,
            segments: payload.segments,
          })
        : this.usersService.update(this.dialogUser()!.id, {
            username: payload.username,
            firstName: payload.firstName,
            lastName: payload.lastName,
            email: payload.email,
            roles: payload.roles,
            segments: payload.segments,
          });

    request$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.dialogBusy.set(false);
        this.dialogOpen.set(false);
        this.reload();
        this.messagesService.load();
      },
      error: (err: unknown) => {
        this.dialogBusy.set(false);
        this.dialogError.set(readApiError(err, 'Could not save user.'));
      },
    });
  }

  openRemove(user: User): void {
    if (user.id === this.currentUserId()) {
      return;
    }
    this.confirmUser.set(user);
    this.confirmError.set('');
    this.confirmOpen.set(true);
  }

  closeConfirm(): void {
    if (this.confirmBusy()) {
      return;
    }
    this.confirmOpen.set(false);
    this.confirmUser.set(null);
  }

  confirmRemove(): void {
    const user = this.confirmUser();
    if (!user) {
      return;
    }

    this.confirmBusy.set(true);
    this.confirmError.set('');

    this.usersService
      .delete(user.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.confirmBusy.set(false);
          this.confirmOpen.set(false);
          this.confirmUser.set(null);
          this.reload();
          this.messagesService.load();
        },
        error: (err: unknown) => {
          this.confirmBusy.set(false);
          this.confirmError.set(readApiError(err, 'Could not remove user.'));
        },
      });
  }

  joinList(values: string[]): string {
    return values.join(', ');
  }
}
