import { Component, inject, input, output } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthService } from '../../core/auth.service';
import { DialogComponent } from '../../shared/dialog.component';

@Component({
  selector: 'app-password-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" title="Change password" [busy]="auth.busy()" [closable]="!required()" (dismissed)="cancel()"
      [description]="required() ? 'Change your initial password before continuing.' : 'Only you can change your password.'">
      <form id="password-form" [formGroup]="form" (ngSubmit)="save()" class="grid gap-3">
        <label>Current password<input class="block w-full rounded border p-2" type="password" formControlName="currentPassword" autocomplete="current-password" maxlength="1024" data-dialog-initial-focus /></label>
        <label>New password<input class="block w-full rounded border p-2" type="password" formControlName="newPassword" autocomplete="new-password" minlength="12" maxlength="128" /></label>
        <label>Confirm new password<input class="block w-full rounded border p-2" type="password" formControlName="confirmation" autocomplete="new-password" maxlength="128" /></label>
        <p>Use 12–128 characters. You will sign in again after saving.</p>
        @if (error || auth.error()) { <p role="alert">{{ error || auth.error() }}</p> }
      </form>
      <div dialog-actions>
        <button class="primary" type="submit" form="password-form" [disabled]="auth.busy()">Change password</button>
        @if (!required()) { <button class="cancel-button" type="button" [disabled]="auth.busy()" (click)="cancel()">Cancel</button> }
        @else { <button class="secondary" type="button" [disabled]="auth.busy()" (click)="signOut()">Sign out</button> }
      </div>
    </app-dialog>`
})
export class PasswordDialogComponent {
  readonly auth = inject(AuthService);
  readonly open = input(false);
  readonly required = input(false);
  readonly closed = output<void>();
  error = '';
  readonly form = new FormGroup({
    currentPassword: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.maxLength(1024)] }),
    newPassword: new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(12), Validators.maxLength(128)] }),
    confirmation: new FormControl('', { nonNullable: true, validators: [Validators.required] })
  });
  cancel(): void { if (!this.required() && !this.auth.busy()) { this.form.reset(); this.error = ''; this.closed.emit(); } }
  async signOut(): Promise<void> { if (await this.auth.logout()) { this.form.reset(); this.closed.emit(); } }
  async save(): Promise<void> {
    this.error = '';
    const value = this.form.getRawValue();
    if (this.form.invalid) { this.error = 'Enter your current password and a new password of 12–128 characters.'; return; }
    if (value.newPassword !== value.confirmation) { this.error = 'New passwords must match.'; return; }
    if (await this.auth.changePassword(value.currentPassword, value.newPassword)) { this.form.reset(); this.closed.emit(); }
  }
}
