import { Component, effect, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiError, UserAccount } from '../../api';
import { DialogComponent } from '../../shared/dialog.component';
import { AccessService, temporaryPassword } from './access.service';

/** M07 reset: sets a temporary password, unlocks the account and signs the user out; they must change it at next sign-in. */
@Component({
  selector: 'app-reset-password-dialog', imports: [ReactiveFormsModule, DialogComponent],
  template: `
    <app-dialog [open]="open()" [busy]="busy()" (dismissed)="close()" title="Reset password"
      description="The user is signed out and must change this temporary password at next sign-in. A locked account is unlocked.">
      @if (user(); as u) {
        <form id="reset-password-form" (submit)="$event.preventDefault(); confirm()" class="grid gap-3" novalidate>
          <p class="text-sm">User: <strong>{{ u.username }}</strong></p>
          <label>Temporary password<span class="text-red-600" aria-hidden="true"> *</span>
            <span class="mt-1 flex gap-2">
              <input class="min-w-0 flex-1 font-mono" [formControl]="password" maxlength="128" autocomplete="new-password" spellcheck="false" required
                aria-required="true" [attr.aria-invalid]="password.invalid && submitted()" data-dialog-initial-focus />
              <button type="button" class="secondary" [disabled]="busy()" (click)="generate()">Generate</button>
            </span>
            <span class="mt-1 block text-xs text-slate-500">At least 4 characters. Give it to the user privately.</span>
          </label>
          @if (submitted() && password.invalid) { <p class="field-error" role="alert">Use a temporary password of at least 4 characters.</p> }
          @if (error()) { <p role="alert" class="error-notice">{{ error() }}</p> }
        </form>
      }
      <div dialog-actions>
        <button type="submit" form="reset-password-form" class="primary" [disabled]="busy()">{{ busy() ? 'Resetting…' : 'Reset password' }}</button>
        <button type="button" class="cancel-button" [disabled]="busy()" (click)="close()">Cancel</button>
      </div>
    </app-dialog>`
})
export class ResetPasswordDialogComponent {
  private readonly access = inject(AccessService);
  readonly open = input(false);
  readonly user = input<UserAccount | null>(null);
  readonly reset = output<{ user: UserAccount; password: string }>();
  readonly closed = output<void>();
  readonly busy = signal(false);
  readonly submitted = signal(false);
  readonly error = signal('');
  readonly password = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(4), Validators.maxLength(128)] });

  constructor() {
    effect(() => { if (this.open()) { this.password.reset(''); this.submitted.set(false); this.error.set(''); } });
  }

  generate(): void { this.password.setValue(temporaryPassword()); }

  async confirm(): Promise<void> {
    const u = this.user();
    if (!u || this.busy()) return;
    this.submitted.set(true); this.error.set('');
    if (this.password.invalid) return;
    this.busy.set(true);
    try {
      const updated = await this.access.resetPassword(u.id, u.version, this.password.value);
      this.reset.emit({ user: updated, password: this.password.value }); this.closed.emit();
    } catch (error) {
      const failure = error instanceof ApiError ? error : null;
      this.error.set(failure?.status === 409 ? 'This user was changed since the list was loaded. Close, refresh the list and try again.'
        : failure?.detail || failure?.message || 'The password could not be reset. Please try again.');
    } finally { this.busy.set(false); }
  }

  close(): void { if (!this.busy()) this.closed.emit(); }
}
