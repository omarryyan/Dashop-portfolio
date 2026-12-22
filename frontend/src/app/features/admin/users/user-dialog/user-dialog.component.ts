import {
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { KNOWN_ROLES, KNOWN_SEGMENTS, User } from '@core/users';
import { ConfirmDialogComponent } from '../../../../shared/confirm-dialog/confirm-dialog.component';
import { attachDialogFocusTrap } from '../../../../shared/dialog-focus';

export type UserDialogMode = 'add' | 'edit';

export interface UserDialogSave {
  username: string;
  firstName: string;
  lastName: string;
  email: string;
  password?: string;
  roles: string[];
  segments: string[];
}

interface InitialSnapshot {
  username: string;
  firstName: string;
  lastName: string;
  email: string;
  password: string;
  roles: string[];
  segments: string[];
}

@Component({
  selector: 'app-user-dialog',
  imports: [ReactiveFormsModule, ConfirmDialogComponent],
  templateUrl: './user-dialog.component.html',
  styleUrl: './user-dialog.component.scss',
})
export class UserDialogComponent {
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogRef = viewChild<ElementRef<HTMLElement>>('dialogEl');

  readonly mode = input.required<UserDialogMode>();
  readonly user = input<User | null>(null);
  readonly serverError = input('');
  readonly busy = input(false);
  /** An Admin cannot clear the Admin role on their own account. */
  readonly lockOwnAdmin = input(false);

  readonly closed = output<void>();
  readonly saved = output<UserDialogSave>();

  readonly knownRoles = KNOWN_ROLES;
  readonly knownSegments = KNOWN_SEGMENTS;

  readonly title = computed(() => (this.mode() === 'add' ? 'Add user' : 'Edit user'));

  readonly form = new FormGroup({
    username: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    firstName: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    lastName: new FormControl('', { nonNullable: true, validators: [Validators.required] }),
    email: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.email],
    }),
    password: new FormControl('', { nonNullable: true }),
  });

  readonly selectedRoles = signal<string[]>([]);
  readonly selectedSegments = signal<string[]>([]);
  readonly selectionError = signal('');
  readonly confirmDiscardOpen = signal(false);

  private initialSnapshot: InitialSnapshot = {
    username: '',
    firstName: '',
    lastName: '',
    email: '',
    password: '',
    roles: [],
    segments: [],
  };

  constructor() {
    afterNextRender(() => {
      const el = this.dialogRef()?.nativeElement;
      if (!el) {
        return;
      }
      const cleanup = attachDialogFocusTrap(el, () => {
        if (!this.busy() && !this.confirmDiscardOpen()) {
          this.requestClose();
        }
      });
      this.destroyRef.onDestroy(cleanup);
    });

    effect(() => {
      const mode = this.mode();
      const user = this.user();
      this.selectionError.set('');
      this.confirmDiscardOpen.set(false);

      if (mode === 'edit' && user) {
        this.initialSnapshot = {
          username: user.username,
          firstName: user.firstName,
          lastName: user.lastName,
          email: user.email,
          password: '',
          roles: [...user.roles],
          segments: [...user.segments],
        };
        this.form.reset({
          username: user.username,
          firstName: user.firstName,
          lastName: user.lastName,
          email: user.email,
          password: '',
        });
        this.selectedRoles.set([...user.roles]);
        this.selectedSegments.set([...user.segments]);
        this.form.controls.password.clearValidators();
      } else {
        this.initialSnapshot = {
          username: '',
          firstName: '',
          lastName: '',
          email: '',
          password: '',
          roles: [],
          segments: [],
        };
        this.form.reset({
          username: '',
          firstName: '',
          lastName: '',
          email: '',
          password: '',
        });
        this.selectedRoles.set([]);
        this.selectedSegments.set([]);
        this.form.controls.password.setValidators([Validators.required]);
      }

      this.form.controls.password.updateValueAndValidity({ emitEvent: false });
    });
  }

  hasUnsavedChanges(): boolean {
    const value = this.form.getRawValue();
    const init = this.initialSnapshot;
    return (
      value.username !== init.username ||
      value.firstName !== init.firstName ||
      value.lastName !== init.lastName ||
      value.email !== init.email ||
      value.password !== init.password ||
      !sameStringSet(this.selectedRoles(), init.roles) ||
      !sameStringSet(this.selectedSegments(), init.segments)
    );
  }

  requestClose(): void {
    if (this.busy()) {
      return;
    }
    if (this.hasUnsavedChanges()) {
      this.confirmDiscardOpen.set(true);
      return;
    }
    this.closed.emit();
  }

  confirmDiscard(): void {
    this.confirmDiscardOpen.set(false);
    this.closed.emit();
  }

  toggleRole(role: string, checked: boolean): void {
    if (role === 'Admin' && this.lockOwnAdmin() && !checked) {
      return;
    }
    this.selectedRoles.update((roles) =>
      checked ? [...roles, role] : roles.filter((item) => item !== role),
    );
    if (this.selectedRoles().length > 0) {
      this.selectionError.set('');
    }
  }

  toggleSegment(segment: string, checked: boolean): void {
    this.selectedSegments.update((segments) =>
      checked ? [...segments, segment] : segments.filter((item) => item !== segment),
    );
  }

  isRoleSelected(role: string): boolean {
    return this.selectedRoles().includes(role);
  }

  isSegmentSelected(segment: string): boolean {
    return this.selectedSegments().includes(segment);
  }

  submit(): void {
    this.selectionError.set('');
    this.form.markAllAsTouched();

    if (this.form.invalid) {
      return;
    }

    if (this.selectedRoles().length === 0) {
      this.selectionError.set('Select at least one role.');
      return;
    }

    const value = this.form.getRawValue();
    const payload: UserDialogSave = {
      username: value.username.trim(),
      firstName: value.firstName.trim(),
      lastName: value.lastName.trim(),
      email: value.email.trim(),
      roles: this.selectedRoles(),
      segments: this.selectedSegments(),
    };

    if (this.mode() === 'add') {
      payload.password = value.password;
    }

    this.saved.emit(payload);
  }
}

function sameStringSet(a: string[], b: string[]): boolean {
  if (a.length !== b.length) {
    return false;
  }
  const setA = new Set(a);
  return b.every((item) => setA.has(item));
}
