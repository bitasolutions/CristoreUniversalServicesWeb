import { afterNextRender, Component, ElementRef, inject, signal, viewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthService } from '../../core/auth.service';
import { DialogService } from '../../shared/dialog.service';
import { APP_VERSION } from '../../version';

@Component({
  selector: 'app-login',
  imports: [ReactiveFormsModule],
  host: { class: 'login-screen' },
  template: `
    <section class="login-card" aria-labelledby="login-title">
      <div class="login-card-body">
        <p class="eyebrow mt-5 text-lg">Cristore Services Management</p>

        @if (auth.error()) {
          <p id="login-error" role="alert" class="error-notice mt-5">{{ auth.error() }}</p>
        }
        <form
          id="login-form"
          [formGroup]="form"
          (ngSubmit)="submit()"
          class="mt-6 space-y-5"
          [attr.aria-busy]="auth.busy()"
        >
          <div class="form-field">
            <label for="tenant-code">Company code</label>
            <div class="locked-field" [class.is-locked]="locked()">
              <input
                #tenantInput
                id="tenant-code"
                formControlName="tenantCode"
                autocomplete="organization"
                autocapitalize="none"
                spellcheck="false"
                maxlength="50"
                [readOnly]="auth.busy() || locked()"
                [attr.aria-invalid]="invalid('tenantCode')"
                aria-describedby="tenant-help"
                required
              />
              @if (locked()) {
                <button
                  type="button"
                  class="locked-field-clear"
                  aria-label="Clear the company code"
                  title="Clear the company code"
                  [disabled]="auth.busy()"
                  (click)="clearCompany()"
                >
                  &#x2715;
                </button>
              }
            </div>
          </div>
          <div class="form-field">
            <label for="username">Username</label>
            <input
              #usernameInput
              id="username"
              formControlName="username"
              autocomplete="username"
              autocapitalize="none"
              spellcheck="false"
              maxlength="100"
              [readOnly]="auth.busy()"
              [attr.aria-invalid]="invalid('username')"
              [attr.aria-describedby]="invalid('username') ? 'username-help' : null"
              required
            />
            @if (invalid('username')) {
              <p id="username-help" class="field-error">Enter your username.</p>
            }
          </div>
          <div class="form-field">
            <label for="password">Password</label>
            <input
              #passwordInput
              id="password"
              formControlName="password"
              type="password"
              autocomplete="current-password"
              maxlength="1024"
              [readOnly]="auth.busy()"
              [attr.aria-invalid]="invalid('password')"
              [attr.aria-describedby]="invalid('password') ? 'password-help' : null"
              required
            />
            @if (invalid('password')) {
              <p id="password-help" class="field-error">Enter your password.</p>
            }
          </div>
        </form>
      </div>
      <footer class="login-footer">
        <button type="submit" form="login-form" class="primary w-full" [disabled]="auth.busy()">
          {{ auth.busy() ? 'Signing in…' : 'Sign in' }}
        </button>
      </footer>
    </section>
    <p class="login-note">Your company. Your secure workspace.</p>
    <p class="login-version">Cristore Services v{{ version }}</p>
  `,
})
export class LoginComponent {
  /** v3: version.json at the repo root. */
  readonly version = APP_VERSION;
  readonly auth = inject(AuthService);
  readonly form = inject(FormBuilder).nonNullable.group({
    tenantCode: [
      '',
      [
        Validators.required,
        Validators.maxLength(50),
        Validators.pattern(/^[a-zA-Z0-9][a-zA-Z0-9_-]{0,49}$/),
      ],
    ],
    username: ['', [Validators.required, Validators.maxLength(100), Validators.pattern(/\S/)]],
    password: ['', [Validators.required, Validators.maxLength(1024)]],
  });
  private readonly dialogs = inject(DialogService);
  private readonly tenantInput = viewChild.required<ElementRef<HTMLInputElement>>('tenantInput');
  private readonly usernameInput =
    viewChild.required<ElementRef<HTMLInputElement>>('usernameInput');
  private readonly passwordInput =
    viewChild.required<ElementRef<HTMLInputElement>>('passwordInput');
  /** Owner, 27 Dec 2026: the code of the last sign-in stays locked so it is not changed by accident; X clears it after a confirm. */
  readonly locked = signal(false);

  constructor() {
    const saved = this.auth.rememberedCompany();
    if (saved) {
      this.form.controls.tenantCode.setValue(saved);
      this.locked.set(true);
    }
    // After an idle sign-out the username is kept and the cursor waits in the (empty) password box.
    const username = this.auth.idleUsername();
    if (username) this.form.controls.username.setValue(username);
    afterNextRender(() =>
      (username && this.locked()
        ? this.passwordInput()
        : this.locked()
          ? this.usernameInput()
          : this.tenantInput()
      ).nativeElement.focus(),
    );
  }
  async clearCompany(): Promise<void> {
    const code = this.form.controls.tenantCode.value;
    const ok = await this.dialogs.confirm(
      'Clear company code',
      `Clear the company code "${code}"? You will need to type a company code to sign in.`,
      'Clear',
      'Cancel',
    );
    if (!ok) return;
    this.auth.forgetCompany();
    this.locked.set(false);
    this.form.controls.tenantCode.reset('');
    setTimeout(() => this.tenantInput().nativeElement.focus());
  }
  invalid(field: 'tenantCode' | 'username' | 'password'): boolean {
    const control = this.form.controls[field];
    return control.touched && control.invalid;
  }
  async submit(): Promise<void> {
    if (this.auth.busy()) return;
    this.form.controls.tenantCode.setValue(this.form.controls.tenantCode.value.trim());
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    await this.auth.login(this.form.getRawValue());
    this.form.controls.password.reset('');
  }
}
