import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ConfirmDialogComponent } from './confirm-dialog.component';

describe('ConfirmDialogComponent', () => {
  let fixture: ComponentFixture<ConfirmDialogComponent>;
  let cancelled: number;
  let confirmed: number;

  function press(key: string): void {
    document.dispatchEvent(new KeyboardEvent('keydown', { key }));
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [ConfirmDialogComponent] }).compileComponents();
    fixture = TestBed.createComponent(ConfirmDialogComponent);
    cancelled = 0;
    confirmed = 0;
    fixture.componentInstance.cancelled.subscribe(() => cancelled++);
    fixture.componentInstance.confirmed.subscribe(() => confirmed++);
    fixture.detectChanges();
    await fixture.whenStable();
  });

  it('ignores backdrop clicks', () => {
    fixture.nativeElement.querySelector('.overlay').click();

    expect(cancelled).toBe(0);
  });

  it('cancels with Escape and with Cancel, and confirms with the confirm button', () => {
    press('Escape');
    fixture.nativeElement.querySelector('.btn--outline').click();
    fixture.nativeElement.querySelector('.btn--danger').click();

    expect(cancelled).toBe(2);
    expect(confirmed).toBe(1);
  });

  it('cannot be dismissed while the operation is in progress', () => {
    fixture.componentRef.setInput('busy', true);
    fixture.detectChanges();

    press('Escape');

    expect(cancelled).toBe(0);
    expect(fixture.nativeElement.querySelector('.btn--outline').disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('.btn--danger').disabled).toBe(true);
  });
});
