import {
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  effect,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  ValidatorFn,
} from '@angular/forms';
import { attachDialogFocusTrap } from '../../../shared/dialog-focus';
import { CreateNotificationRequest } from './notifications.models';

@Component({
  selector: 'app-notification-dialog',
  imports: [ReactiveFormsModule],
  templateUrl: './notification-dialog.component.html',
  styleUrl: './notification-dialog.component.scss',
})
export class NotificationDialogComponent {
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogRef = viewChild<ElementRef<HTMLElement>>('dialogEl');

  readonly busy = input(false);
  readonly serverError = input('');

  readonly closed = output<void>();
  readonly sent = output<CreateNotificationRequest>();

  readonly form = new FormGroup({
    title: new FormControl('', {
      nonNullable: true,
      validators: [trimmedRequired, trimmedMaxLength(120)],
    }),
    body: new FormControl('', {
      nonNullable: true,
      validators: [trimmedRequired, trimmedMaxLength(1000)],
    }),
    severity: new FormControl('Info', {
      nonNullable: true,
      validators: [trimmedRequired, severityValue],
    }),
  });

  constructor() {
    afterNextRender(() => {
      const el = this.dialogRef()?.nativeElement;
      if (!el) {
        return;
      }
      const cleanup = attachDialogFocusTrap(el, () => this.requestClose());
      this.destroyRef.onDestroy(cleanup);
    });

    effect(() => {
      if (this.busy()) {
        this.form.disable({ emitEvent: false });
      } else {
        this.form.enable({ emitEvent: false });
      }
    });
  }

  requestClose(): void {
    if (this.busy()) {
      return;
    }
    this.closed.emit();
  }

  send(): void {
    if (this.busy() || this.form.invalid) {
      return;
    }

    const raw = this.form.getRawValue();
    this.sent.emit({
      title: raw.title.trim(),
      body: raw.body.trim(),
      severity: raw.severity.trim(),
    });
  }
}

/** Matches the API, which trims before [Required]. Spaces alone are empty. */
function trimmedRequired(control: AbstractControl): ValidationErrors | null {
  const value = typeof control.value === 'string' ? control.value.trim() : '';
  return value.length === 0 ? { required: true } : null;
}

/** Matches the API, which trims before [MaxLength]. */
function trimmedMaxLength(max: number): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value = typeof control.value === 'string' ? control.value.trim() : '';
    return value.length > max
      ? { maxlength: { requiredLength: max, actualLength: value.length } }
      : null;
  };
}

function severityValue(control: AbstractControl): ValidationErrors | null {
  const value = typeof control.value === 'string' ? control.value.trim() : '';
  return value === 'Info' || value === 'Warning' || value === 'Critical' ? null : { severity: true };
}
