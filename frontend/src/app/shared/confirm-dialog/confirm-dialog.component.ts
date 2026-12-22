import {
  Component,
  DestroyRef,
  ElementRef,
  afterNextRender,
  inject,
  input,
  output,
  viewChild,
} from '@angular/core';
import { attachDialogFocusTrap } from '../dialog-focus';

@Component({
  selector: 'app-confirm-dialog',
  templateUrl: './confirm-dialog.component.html',
  styleUrl: './confirm-dialog.component.scss',
})
export class ConfirmDialogComponent {
  private readonly destroyRef = inject(DestroyRef);
  private readonly dialogRef = viewChild<ElementRef<HTMLElement>>('dialogEl');

  readonly title = input('Confirm');
  readonly message = input('');
  readonly confirmLabel = input('Remove');
  readonly busy = input(false);
  readonly error = input('');

  readonly cancelled = output<void>();
  readonly confirmed = output<void>();

  constructor() {
    afterNextRender(() => {
      const el = this.dialogRef()?.nativeElement;
      if (!el) {
        return;
      }
      const cleanup = attachDialogFocusTrap(el, () => {
        if (!this.busy()) {
          this.cancelled.emit();
        }
      });
      this.destroyRef.onDestroy(cleanup);
    });
  }
}
