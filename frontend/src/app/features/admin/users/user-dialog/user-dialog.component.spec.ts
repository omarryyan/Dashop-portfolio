import { ComponentFixture, TestBed } from '@angular/core/testing';
import { User } from '@core/users';
import { UserDialogComponent, UserDialogMode, UserDialogSave } from './user-dialog.component';

const existingUser: User = {
  id: '1',
  username: 'jdoe',
  firstName: 'John',
  lastName: 'Doe',
  email: 'jdoe@example.com',
  roles: ['Viewer'],
  segments: ['All'],
};

describe('UserDialogComponent', () => {
  let fixture: ComponentFixture<UserDialogComponent>;
  let dialog: UserDialogComponent;
  let saved: UserDialogSave[];

  async function open(mode: UserDialogMode, user: User | null = null): Promise<void> {
    fixture.componentRef.setInput('mode', mode);
    fixture.componentRef.setInput('user', user);
    fixture.detectChanges();
    await fixture.whenStable();
  }

  function fillValid(password = ''): void {
    dialog.form.setValue({
      username: 'newuser',
      firstName: 'New',
      lastName: 'User',
      email: 'new@example.com',
      password,
    });
  }

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [UserDialogComponent] }).compileComponents();

    fixture = TestBed.createComponent(UserDialogComponent);
    dialog = fixture.componentInstance;
    saved = [];
    dialog.saved.subscribe((value) => saved.push(value));
  });

  it('add mode: all fields are required, including the password', async () => {
    await open('add');

    expect(dialog.title()).toBe('Add user');
    expect(dialog.form.valid).toBe(false);
    for (const control of Object.values(dialog.form.controls)) {
      expect(control.hasError('required')).toBe(true);
    }
  });

  it('rejects an invalid email', async () => {
    await open('add');
    fillValid('Secret123@');
    dialog.form.controls.email.setValue('nope');

    expect(dialog.form.controls.email.hasError('email')).toBe(true);
    dialog.toggleRole('Viewer', true);
    dialog.submit();
    expect(saved).toEqual([]);
  });

  it('edit mode: fills the form and does not require a password', async () => {
    await open('edit', existingUser);

    expect(dialog.title()).toBe('Edit user');
    expect(dialog.form.getRawValue()).toEqual({
      username: 'jdoe',
      firstName: 'John',
      lastName: 'Doe',
      email: 'jdoe@example.com',
      password: '',
    });
    expect(dialog.form.valid).toBe(true);
    expect(dialog.isRoleSelected('Viewer')).toBe(true);
  });

  it('requires at least one role before saving', async () => {
    await open('add');
    fillValid('Secret123@');

    dialog.submit();

    expect(dialog.selectionError()).toBe('Select at least one role.');
    expect(saved).toEqual([]);
  });

  it('add mode: emits the trimmed values with the password', async () => {
    await open('add');
    fillValid('Secret123@');
    dialog.form.controls.username.setValue('  newuser  ');
    dialog.toggleRole('Operator', true);
    dialog.toggleSegment('All', true);

    dialog.submit();

    expect(saved).toEqual([
      {
        username: 'newuser',
        firstName: 'New',
        lastName: 'User',
        email: 'new@example.com',
        password: 'Secret123@',
        roles: ['Operator'],
        segments: ['All'],
      },
    ]);
  });

  it('edit mode: emits changes without a password', async () => {
    await open('edit', existingUser);
    dialog.form.controls.firstName.setValue('Johnny');

    dialog.submit();

    expect(saved).toHaveLength(1);
    expect(saved[0].firstName).toBe('Johnny');
    expect(saved[0].password).toBeUndefined();
  });

  describe('dismissal', () => {
    let closed: number;

    function press(key: string): void {
      document.dispatchEvent(new KeyboardEvent('keydown', { key }));
    }

    beforeEach(() => {
      closed = 0;
      dialog.closed.subscribe(() => closed++);
    });

    it('ignores backdrop clicks', async () => {
      await open('add');

      fixture.nativeElement.querySelector('.overlay').click();

      expect(closed).toBe(0);
    });

    it('closes with Escape and with Cancel', async () => {
      await open('add');

      press('Escape');
      fixture.nativeElement.querySelector('.btn--outline').click();

      expect(closed).toBe(2);
    });

    it('cannot be dismissed while saving', async () => {
      await open('add');
      fixture.componentRef.setInput('busy', true);
      fixture.detectChanges();

      press('Escape');

      expect(closed).toBe(0);
      expect(fixture.nativeElement.querySelector('.btn--outline').disabled).toBe(true);
    });

    it('asks for confirmation before discarding unsaved changes in add mode', async () => {
      await open('add');
      dialog.form.controls.username.setValue('draft');

      fixture.nativeElement.querySelector('.btn--outline').click();
      fixture.detectChanges();

      expect(closed).toBe(0);
      expect(dialog.confirmDiscardOpen()).toBe(true);

      // Cancel keeps editing.
      fixture.nativeElement.querySelector('[role="alertdialog"] .btn--outline').click();
      fixture.detectChanges();
      expect(dialog.confirmDiscardOpen()).toBe(false);
      expect(closed).toBe(0);

      // Escape opens confirmation again, Discard closes the dialog.
      press('Escape');
      fixture.detectChanges();
      expect(dialog.confirmDiscardOpen()).toBe(true);

      fixture.nativeElement.querySelector('[role="alertdialog"] .btn--danger').click();
      fixture.detectChanges();
      expect(closed).toBe(1);
    });

    it('asks for confirmation when roles or fields change in edit mode', async () => {
      await open('edit', existingUser);
      dialog.toggleRole('Admin', true);

      press('Escape');
      fixture.detectChanges();

      expect(closed).toBe(0);
      expect(dialog.confirmDiscardOpen()).toBe(true);

      fixture.nativeElement.querySelector('[role="alertdialog"] .btn--danger').click();
      fixture.detectChanges();
      expect(closed).toBe(1);
    });
  });

  it('does not let an admin clear their own Admin role', async () => {
    fixture.componentRef.setInput('lockOwnAdmin', true);
    await open('edit', { ...existingUser, roles: ['Admin', 'Operator'] });

    const adminBox = fixture.nativeElement.querySelectorAll('input[type="checkbox"]')[0] as HTMLInputElement;
    expect(adminBox.disabled).toBe(true);
    expect(adminBox.title).toBe('You cannot remove your own Admin role.');

    dialog.toggleRole('Admin', false);
    dialog.toggleRole('Viewer', true);
    expect(dialog.selectedRoles()).toEqual(['Admin', 'Operator', 'Viewer']);
  });

  it('toggles role and segment selection', async () => {
    await open('add');

    dialog.toggleRole('Admin', true);
    dialog.toggleRole('Viewer', true);
    dialog.toggleRole('Admin', false);
    dialog.toggleSegment('Science', true);

    expect(dialog.selectedRoles()).toEqual(['Viewer']);
    expect(dialog.isSegmentSelected('Science')).toBe(true);
  });
});
