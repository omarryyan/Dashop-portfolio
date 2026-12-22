import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CreateNotificationRequest } from './notifications.models';
import { NotificationDialogComponent } from './notification-dialog.component';

describe('NotificationDialogComponent', () => {
  let fixture: ComponentFixture<NotificationDialogComponent>;
  let dialog: NotificationDialogComponent;
  let sent: CreateNotificationRequest[];
  let closed: number;

  function sendButton(): HTMLButtonElement {
    fixture.detectChanges();
    return fixture.nativeElement.querySelector('button[type="submit"]');
  }

  function press(key: string): void {
    document.dispatchEvent(new KeyboardEvent('keydown', { key }));
  }

  async function open(): Promise<void> {
    fixture.detectChanges();
    await fixture.whenStable();
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [NotificationDialogComponent],
    }).compileComponents();

    fixture = TestBed.createComponent(NotificationDialogComponent);
    dialog = fixture.componentInstance;
    sent = [];
    closed = 0;
    dialog.sent.subscribe((value) => sent.push(value));
    dialog.closed.subscribe(() => closed++);
  });

  it('keeps Send disabled and shows no field errors for an empty form', async () => {
    await open();

    expect(dialog.form.invalid).toBe(true);
    expect(sendButton().disabled).toBe(true);
    dialog.send();

    expect(sent).toHaveLength(0);
    expect(fixture.nativeElement.querySelector('.field__error')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('Title is required.');
  });

  it('keeps Send disabled for whitespace-only title and body', async () => {
    await open();
    dialog.form.setValue({ title: '   ', body: ' \n ', severity: 'Info' });

    expect(dialog.form.controls.title.hasError('required')).toBe(true);
    expect(dialog.form.controls.body.hasError('required')).toBe(true);
    expect(sendButton().disabled).toBe(true);
    dialog.send();

    expect(sent).toHaveLength(0);
  });

  it('keeps Send disabled when the title or body is too long', async () => {
    await open();
    dialog.form.setValue({ title: 'a'.repeat(121), body: 'Body', severity: 'Info' });
    expect(sendButton().disabled).toBe(true);

    dialog.form.setValue({ title: 'Title', body: 'b'.repeat(1001), severity: 'Critical' });
    expect(sendButton().disabled).toBe(true);
    dialog.send();

    expect(sent).toHaveLength(0);
  });

  it('keeps Send disabled for a severity outside Info, Warning, and Critical', async () => {
    await open();
    dialog.form.setValue({ title: 'Title', body: 'Body', severity: 'info' });

    expect(dialog.form.controls.severity.hasError('severity')).toBe(true);
    expect(sendButton().disabled).toBe(true);
    dialog.send();

    expect(sent).toHaveLength(0);
  });

  it('emits trimmed title, body, and severity', async () => {
    await open();
    dialog.form.setValue({
      title: '  Disk almost full  ',
      body: '  Check the log disk.  ',
      severity: 'Warning',
    });

    expect(sendButton().disabled).toBe(false);
    dialog.send();

    expect(sent).toEqual([
      {
        title: 'Disk almost full',
        body: 'Check the log disk.',
        severity: 'Warning',
      },
    ]);
  });

  it('ignores a backdrop click and closes from Cancel or Escape', async () => {
    await open();

    fixture.nativeElement.querySelector('.overlay').click();
    expect(closed).toBe(0);

    fixture.nativeElement.querySelector('.btn--outline').click();
    press('Escape');

    expect(closed).toBe(2);
  });

  it('does not close or edit while a send is in progress', async () => {
    await open();
    dialog.form.setValue({ title: 'Title', body: 'Body', severity: 'Info' });
    fixture.componentRef.setInput('busy', true);
    fixture.detectChanges();

    press('Escape');
    fixture.nativeElement.querySelector('.btn--outline').click();
    dialog.send();

    expect(closed).toBe(0);
    expect(sent).toHaveLength(0);
    expect(fixture.nativeElement.querySelector('input').disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('textarea').disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('select').disabled).toBe(true);
    expect(fixture.nativeElement.querySelector('.btn--outline').disabled).toBe(true);
    expect(sendButton().disabled).toBe(true);
  });
});
